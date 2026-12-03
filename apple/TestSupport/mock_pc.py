"""Loopback fixture for the Apple client's TLS, pairing and retry integration tests."""
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import hashlib
import json
import os
from socketserver import TCPServer
import time
import threading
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
        role = self.server.role
        if role != "ordinary":
            with (root / "route-trace.jsonl").open("a", encoding="utf-8") as output:
                output.write(json.dumps({"peer":role,"method":self.command,"path":address.path,"id":body.get("id")}) + "\n")
        if address.path == "/v1/pair" and self.command == "POST":
            if role not in ("ordinary", "before"):
                return self.packet(405, {})
            return self.packet(200, {"token": token}) if body.get("code") == "a-test-grant-123456" else self.packet(403, {})
        if role in ("revoked", "foreign") or self.headers.get("Authorization") != "Bearer " + token:
            return self.packet(401, {})
        if address.path == "/v1/device" and self.command == "GET":
            if role == "slow":
                time.sleep(8)
            if role == "bad-version":
                return self.packet(200, {"version": 2})
            if role == "bad-status":
                return self.packet(202, {"version": 1})
            return self.packet(200, {"version": 1})
        if role == "before" and address.path in ("/v1/entries", "/v1/tasks/t1") and self.command in ("POST", "PUT"):
            return self.packet(503, {})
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
            if role == "ordinary" and "--ipad" in sys.argv:
                with (root / "ordinary-receipts.jsonl").open("a", encoding="utf-8") as output:
                    output.write(json.dumps({"id": body["id"], "text": body["text"]}) + "\n")
                if body["text"] == "Retained pending QA":
                    return self.packet(503, {})
            if role == "before":
                # The PC applied it; the handset did not receive a successful acknowledgement.
                return self.packet(503, {})
            (root / ("sent.txt" if role == "ordinary" else "moved-sent.txt")).write_text(body["text"], encoding="utf-8")
        elif address.path == "/v1/handoffs" and self.command == "GET":
            return self.packet(200, {"items": list(incoming.values())})
        elif address.path.startswith("/v1/handoffs/") and self.command == "DELETE":
            incoming.pop(address.path.split("/")[-1], None)
        else:
            return self.packet(404, {})
        self.packet(200, {"ok": True})

    do_GET = do_POST = do_PUT = do_DELETE = route

class NumericAddressHTTPServer(ThreadingHTTPServer):
    def server_bind(self):
        # All fixture peers use numeric addresses. Reverse DNS can stall for unregistered private aliases.
        TCPServer.server_bind(self)
        self.server_name, self.server_port = self.server_address[:2]

def listener(host, role, pem=cert, private=key):
    server = NumericAddressHTTPServer((host, 0), Handler)
    server.role = role
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(pem, private)
    server.socket = context.wrap_socket(server.socket, server_side=True)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server

old_host = os.environ.get("CTRLDESK_TEST_OLD_HOST", "127.0.0.1")
new_host = os.environ.get("CTRLDESK_TEST_NEW_HOST", "127.0.0.1")
foreign_cert, foreign_key = root / "foreign.pem", root / "foreign.key"
subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-sha256", "-days", "2",
                "-config", str(config), "-keyout", str(foreign_key), "-out", str(foreign_cert)],
               check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
foreign_pin = hashlib.sha256(ssl.PEM_cert_to_DER_cert(foreign_cert.read_text())).hexdigest()
normal = listener("127.0.0.1", "ordinary")
moving = listener(old_host, "before")
servers = {role:listener(new_host, role) for role in ("after", "revoked", "slow", "bad-version", "bad-status")}
foreign = listener(new_host, "foreign", foreign_cert, foreign_key)
ready = {"port":normal.server_port, "pin":pin,
         "oldHost":old_host, "oldPort":moving.server_port, "newHost":new_host,
         "foreignPort":foreign.server_port, "foreignPin":foreign_pin,
         "ports":{role:server.server_port for role,server in servers.items()}}
if "--ipad" in sys.argv:
    ready["meetingDay"] = day
temporary = root / "ready.json.tmp"
temporary.write_text(json.dumps(ready))
temporary.rename(root / "ready.json")
threading.Event().wait()
