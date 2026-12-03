"""Loopback fixture for the Apple client's TLS, pairing and retry integration tests."""
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import hashlib
import json
from pathlib import Path
import ssl
import subprocess
import sys
from urllib.parse import parse_qs, urlsplit

root = Path(sys.argv[1])
config = root / "openssl.cnf"
config.write_text("""[req]
prompt = no
distinguished_name = subject
x509_extensions = leaf
[subject]
CN = CtrlDesk test device
[leaf]
basicConstraints = critical,CA:FALSE
keyUsage = critical,digitalSignature,keyEncipherment
extendedKeyUsage = serverAuth
""")
cert, key = root / "leaf.pem", root / "key.pem"
if not cert.is_file() or not key.is_file():
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-sha256",
                    "-days", "2", "-config", str(config), "-keyout", str(key), "-out", str(cert)],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(cert.read_text())).hexdigest()
token = "fixture-token-6ef2265b"
entries = {}
received_id = "aca85f56-ecc1-4498-9cb6-345ecd6feeb5"
incoming = {received_id: {"id": received_id, "text": "가상 PC 회의 메모", "createdUtc": datetime.now(timezone.utc).isoformat()}}
to_pc = {}
task = {"id": "t1", "title": "가상 도면 승인", "due": "2026-12-03", "done": False, "stamp": "v1"}
if "--ipad" in sys.argv:
    today = datetime.now(timezone.utc).date()
    # The host and iPad can be on different sides of midnight while testing travel dates.
    day, end_day = str(today-timedelta(days=1)), str(today+timedelta(days=1))
    for number, (title, start) in enumerate([("가상 설계 검토", "09:30"), ("도면 회신", "14:00")]):
        example_id = "demo-" + str(number)
        entries[example_id] = {"id":example_id, "title":title, "day":day, "endDay":end_day, "start":start, "end":"",
                        "allDay":False, "kind":"meeting" if number == 0 else "event"}

class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_args):
        pass

    def packet(self, status, value):
        data = json.dumps(value, ensure_ascii=False).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def route(self):
        address = urlsplit(self.path)
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))) or b"{}")
        if address.path == "/v1/pair" and self.command == "POST":
            return self.packet(200, {"token": token}) if body.get("code") == "a-test-grant-123456" else self.packet(403, {})
        if self.headers.get("Authorization") != "Bearer " + token:
            return self.packet(401, {})
        if address.path == "/fixture/redirect":
            self.send_response(307)
            self.send_header("Location", "/fixture/redirected")
            self.end_headers()
            return
        if address.path == "/fixture/redirected":
            return self.packet(200, {"redirectFollowed": True})
        if address.path == "/fixture/to-pc":
            return self.packet(200, {"items":list(to_pc.values())})
        if address.path == "/v1/agenda":
            q = parse_qs(address.query)
            events = [item for item in entries.values() if item["endDay"] >= q["from"][0] and item["day"] <= q["to"][0]]
            return self.packet(200, {"version": 1, "from": q["from"][0], "to": q["to"][0],
                                     "events": events, "tasks": [task]})
        if address.path == "/v1/entries" and self.command == "POST":
            entries[body["id"]] = {"id": body["id"], "title": body["title"], "day": body["day"],
                                   "endDay": body["day"], "start": body["start"], "end": "",
                                   "kind": body["kind"], "allDay": not body["start"]}
        elif address.path == "/v1/tasks/t1" and self.command == "PUT":
            if task["done"] != body["done"] and task["stamp"] != body["stamp"]:
                return self.packet(409, {})
            task["done"], task["stamp"] = body["done"], "v2"
        elif address.path == "/v1/handoffs" and self.command == "POST":
            old = to_pc.get(body["id"])
            if old and old["text"] != body["text"]:
                return self.packet(409, {})
            to_pc[body["id"]] = {"id": body["id"], "text": body["text"],
                                  "createdUtc": datetime.now(timezone.utc).isoformat()}
            (root / "sent.txt").write_text(body["text"], encoding="utf-8")
        elif address.path == "/v1/handoffs" and self.command == "GET":
            return self.packet(200, {"items": list(incoming.values())})
        elif address.path.startswith("/v1/handoffs/") and self.command == "DELETE":
            incoming.pop(address.path.split("/")[-1], None)
        else:
            return self.packet(404, {})
        self.packet(200, {"ok": True})

    do_GET = do_POST = do_PUT = do_DELETE = route

server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.minimum_version = ssl.TLSVersion.TLSv1_2
context.load_cert_chain(cert, key)
server.socket = context.wrap_socket(server.socket, server_side=True)
ready = root / "ready.json.tmp"
ready.write_text(json.dumps({"port":server.server_port, "pin":pin}))
ready.rename(root / "ready.json")
server.serve_forever()
