"""Local synthetic TLS peer for Linux CI. The Windows bridge can use the same checks."""
import argparse
import datetime as dt
import hashlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
from pathlib import Path
import secrets
import ssl
import subprocess
import tempfile
import time
from urllib.parse import parse_qs, urlencode, urlparse
import uuid


def serve(link_path, control=None):
    control = control or link_path.with_suffix(".control")
    control.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="ctrldesk-fixture-") as tmp:
        cert, key = (Path(tmp) / n for n in ("cert.pem", "key.pem"))
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                        "-subj", "/CN=CtrlDesk QA", "-out", str(cert), "-keyout", str(key)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(cert.read_text("ascii"))).hexdigest()
        code = secrets.token_urlsafe(32)
        expires = time.monotonic() + 300
        tokens = []
        mailboxes = {}
        day = dt.date.today().isoformat()
        events = [{"id": "fixture-event", "title": "합성 설계 회의", "day": day, "endDay": day, "start": "09:30", "end": "10:00", "allDay": False, "kind": "meeting"}]
        tasks = [{"id": "fixture-task", "title": "합성 도면 검토", "due": day, "done": False, "stamp": "original"}]
        notes = [{"id": str(uuid.uuid4()), "text": "합성 회의 메모 · ECO 검토", "createdUtc": dt.datetime.now(dt.timezone.utc).isoformat()}]
        entries, inbox = {}, {}

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def reply(self, value, status=200):
                body = json.dumps(value, ensure_ascii=False).encode("utf-8")
                self.send_response(status)
                self.send_header("Content-Type", "application/json; charset=utf-8")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def handle_request(self):
                nonlocal code
                u = urlparse(self.path)
                size = int(self.headers.get("Content-Length", 0))
                body = json.loads(self.rfile.read(size)) if size else {}
                if self.command == "POST" and u.path == "/v1/pair":
                    if (
                        code
                        and time.monotonic() < expires
                        and secrets.compare_digest(body.get("code", ""), code)
                    ):
                        code = ""
                        token = secrets.token_urlsafe(32)
                        tokens.append(token)
                        mailboxes[token] = list(notes)
                        (control / "peer-count.txt").write_text(str(len(tokens)), encoding="ascii")
                        return self.reply({"token": token})
                    return self.reply({}, 401)
                bearer = self.headers.get("Authorization", "")
                token = next(
                    (t for t in tokens if secrets.compare_digest(bearer, "Bearer " + t)), None
                )
                if token is None:
                    return self.reply({}, 401)
                if self.command == "GET" and u.path == "/v1/device":
                    return self.reply({"version": 1})
                if u.path == "/v1/agenda":
                    query = parse_qs(u.query)
                    first, last = query["from"][0], query["to"][0]
                    return self.reply({"version": 1, "from": first, "to": last, "events": [e for e in events if e["day"] <= last and e["endDay"] >= first], "tasks": tasks})
                if self.command == "GET" and u.path == "/v1/handoffs":
                    return self.reply({"items": mailboxes[token]})
                if self.command == "POST" and u.path == "/v1/entries":
                    entry = body["id"]
                    if entry in entries and entries[entry] != body:
                        return self.reply({}, 409)
                    if entry not in entries:
                        entries[entry] = body
                        if body["kind"] == "task":
                            tasks.append({"id": entry, "title": body["title"], "due": body["day"], "done": False, "stamp": "new"})
                        else:
                            events.append(dict(id=entry, title=body["title"], day=body["day"], endDay=body["day"],
                                               start=body["start"], end="", allDay=not body["start"], kind="event"))
                elif self.command == "PUT" and u.path.startswith("/v1/tasks/"):
                    task = next(t for t in tasks if t["id"] == u.path.rsplit("/", 1)[1])
                    if task["done"] != body["done"] and task["stamp"] != body["stamp"]:
                        return self.reply({}, 409)
                    task.update(done=body["done"], stamp="updated")
                elif self.command == "POST" and u.path == "/v1/handoffs":
                    inbox[(token, body["id"])] = body["text"]
                    (control / "inbox-count.txt").write_text(str(len(inbox)), encoding="ascii")
                    link_path.with_suffix(".received").write_text(str(len(inbox)), encoding="ascii")
                elif self.command == "DELETE" and u.path.startswith("/v1/handoffs/"):
                    mailboxes[token] = [
                        n for n in mailboxes[token] if n["id"] != u.path.rsplit("/", 1)[1]
                    ]
                else:
                    return self.reply({}, 404)
                return self.reply({"ok": True})

            do_POST = do_PUT = do_GET = do_DELETE = handle_request

        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.load_cert_chain(str(cert), str(key))

        def listen():
            httpd = HTTPServer(("127.0.0.1", 0), Handler)
            httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)
            httpd.timeout = 0.12
            return httpd

        def publish(path, action, host, port, **extra):
            data = dict(host=host, port=port, pin=pin, **extra)
            temp = path.with_suffix(".tmp")
            temp.write_text("ctrldesk://" + action + "?" + urlencode(data), encoding="ascii")
            temp.replace(path)

        def take(command):
            path = control / command
            if not path.exists():
                return False
            path.unlink()
            return True

        httpd = listen()
        try:
            publish(link_path, "pair", "127.0.0.1", httpd.server_port, code=code)
            while not take("stop"):
                httpd.handle_request()
                if take("new-pair"):
                    code = secrets.token_urlsafe(32)
                    expires = time.monotonic() + 300
                    publish(
                        control / "next-pair.txt", "pair", "127.0.0.1", httpd.server_port, code=code
                    )
                if take("change-address"):
                    new = listen()
                    httpd.server_close()
                    httpd = new
                    code = ""
                    publish(
                        control / "reconnect-uri.txt", "reconnect", "10.0.2.2", httpd.server_port
                    )
                if take("revoke-first"):
                    if tokens:
                        mailboxes.pop(tokens.pop(0), None)
                    (control / "peer-count.txt").write_text(str(len(tokens)), encoding="ascii")
                    (control / "revoked").touch()
        finally:
            httpd.server_close()
            link_path.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--link-file", required=True, type=Path)
    parser.add_argument("--control-dir", type=Path)
    args = parser.parse_args()
    serve(args.link_file, args.control_dir)
