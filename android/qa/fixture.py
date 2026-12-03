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
from urllib.parse import parse_qs, urlencode, urlparse
import uuid


def serve(link_path):
    with tempfile.TemporaryDirectory(prefix="ctrldesk-fixture-") as tmp:
        cert, key = (Path(tmp) / n for n in ("cert.pem", "key.pem"))
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                        "-subj", "/CN=CtrlDesk QA", "-out", str(cert), "-keyout", str(key)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(cert.read_text("ascii"))).hexdigest()
        code, token = secrets.token_urlsafe(32), secrets.token_urlsafe(32)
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
                    if code and secrets.compare_digest(body.get("code", ""), code):
                        code = ""
                        return self.reply({"token": token})
                    return self.reply({}, 401)
                if not secrets.compare_digest(self.headers.get("Authorization", ""), "Bearer " + token):
                    return self.reply({}, 401)
                if u.path == "/v1/agenda":
                    query = parse_qs(u.query)
                    first, last = query["from"][0], query["to"][0]
                    return self.reply({"version": 1, "from": first, "to": last, "events": [e for e in events if e["day"] <= last and e["endDay"] >= first], "tasks": tasks})
                if self.command == "GET" and u.path == "/v1/handoffs":
                    return self.reply({"items": notes})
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
                    inbox[body["id"]] = body["text"]
                    link_path.with_suffix(".received").write_text(str(len(inbox)), encoding="ascii")
                elif self.command == "DELETE" and u.path.startswith("/v1/handoffs/"):
                    notes[:] = [n for n in notes if n["id"] != u.path.rsplit("/", 1)[1]]
                else:
                    return self.reply({}, 404)
                return self.reply({"ok": True})

            do_POST = do_PUT = do_GET = do_DELETE = handle_request

        with HTTPServer(("127.0.0.1", 0), Handler) as httpd:
            ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            ctx.load_cert_chain(str(cert), str(key))
            httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)
            link_path.write_text("ctrldesk://pair?" + urlencode(dict(host="127.0.0.1", port=httpd.server_port, pin=pin, code=code)), encoding="ascii")
            try:
                httpd.serve_forever()
            finally:
                link_path.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--link-file", required=True, type=Path)
    args = parser.parse_args()
    serve(args.link_file)
