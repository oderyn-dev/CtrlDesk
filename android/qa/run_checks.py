"""Run CtrlDesk's device tests on a named, disposable Android emulator."""
import argparse
import hashlib
import hmac
import http.client
import json
import ssl
import uuid
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import re
import subprocess
import time
import urllib.parse

PROJECT = Path(__file__).resolve().parents[1]
PACKAGE = "dev.oderyn.ctrldesk"


def fixture_request(port, pin, method, path, token=None, body=None):
    # Only the disposable loopback peer is allowed here. Authenticate it before sending any header.
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    connection = http.client.HTTPSConnection("127.0.0.1", port, context=ctx, timeout=6)
    try:
        connection.connect()
        fingerprint = hashlib.sha256(connection.sock.getpeercert(binary_form=True)).hexdigest()
        if not hmac.compare_digest(fingerprint, pin):
            raise RuntimeError("Unexpected test fixture certificate")
        headers = {"Content-Type": "application/json"}
        if token:
            headers["Authorization"] = "Bearer " + token
        connection.request(
            method,
            path,
            body=json.dumps(body).encode() if body is not None else None,
            headers=headers,
        )
        result = connection.getresponse()
        data = result.read()
        return result.status, json.loads(data)
    finally:
        connection.close()


def wait_file(path):
    for _ in range(120):
        if path.is_file() and (path.stat().st_size or path.name == "revoked"):
            return
        time.sleep(0.15)
    raise RuntimeError("Missing fixture signal: " + path.name)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--serial", required=True)
    parser.add_argument("--link-file", type=Path, required=True)
    parser.add_argument("--adb", default="adb")
    parser.add_argument("--control-dir", type=Path)
    args = parser.parse_args()
    if not re.fullmatch(r"emulator-\d+", args.serial):
        parser.error("Pass an isolated emulator serial.")
    adb = [args.adb, "-s", args.serial]

    def call(*argv, **opts):
        return subprocess.run([*adb, *map(str, argv)], check=True, **opts)

    if call("shell", "getprop", "ro.kernel.qemu", capture_output=True).stdout.strip() != b"1":
        raise RuntimeError("The specified device must be an emulator.")
    for apk in ["outputs/apk/debug/app-debug.apk", "outputs/apk/androidTest/debug/app-debug-androidTest.apk"]:
        call("install", "-r", "-t", PROJECT / "app/build" / apk)
    for _ in range(100):
        if args.link_file.exists() and args.link_file.stat().st_size:
            break
        time.sleep(0.1)
    link = args.link_file.read_bytes().strip()
    parsed = urllib.parse.urlparse(link.decode("ascii"))
    query = urllib.parse.parse_qs(parsed.query, strict_parsing=True)
    if (parsed.scheme, parsed.netloc, query.get("host")) != ("ctrldesk", "pair", ["127.0.0.1"]):
        raise ValueError("A loopback test fixture is required.")
    port = int(query["port"][0])
    call("reverse", f"tcp:{port}", f"tcp:{port}", stdout=subprocess.DEVNULL)
    try:
        call("shell", "run-as", PACKAGE, "mkdir", "-p", "files")
        call("shell", "run-as", PACKAGE, "tee", "files/qa-pair.txt", input=link, stdout=subprocess.DEVNULL)
        flow = uuid.uuid4().hex if args.control_dir else ""
        runner = f"{PACKAGE}.test/androidx.test.runner.AndroidJUnitRunner"
        invocation = (
            "shell", "am", "instrument", "-w", "-e", "isolated", "true",
            "-e", "class", f"{PACKAGE}.CompanionDeviceTest",
            "-e", "roam", flow or "off", runner,
        )
        with ThreadPoolExecutor(max_workers=1) as executor:
            instrument = executor.submit(call, *invocation, capture_output=True, timeout=210)
            if flow:
                control = args.control_dir
                token_b = None
                for stage in ("move", "revoke"):
                    marker = f"files/qa-{flow}-{stage}"
                    for _ in range(220):
                        if instrument.done():
                            break
                        exists = subprocess.run(
                            [*adb, "shell", "run-as", PACKAGE, "test", "-f", marker],
                            capture_output=True,
                        )
                        if exists.returncode == 0:
                            break
                        time.sleep(0.18)
                    else:
                        raise RuntimeError("Missing Android signal: " + stage)
                    if instrument.done():
                        break
                    if stage == "move":
                        (control / "new-pair").touch()
                        wait_file(control / "next-pair.txt")
                        parts = urllib.parse.parse_qs(
                            urllib.parse.urlparse(
                                (control / "next-pair.txt").read_text(encoding="ascii")
                            ).query
                        )
                        status, body = fixture_request(
                            port,
                            query["pin"][0],
                            "POST",
                            "/v1/pair",
                            body={"code": parts["code"][0], "name": "QA secondary device"},
                        )
                        if status != 200:
                            raise RuntimeError("Second device registration failed")
                        token_b = body["token"]
                        if fixture_request(
                            port,
                            query["pin"][0],
                            "POST",
                            "/v1/pair",
                            body={"code": parts["code"][0], "name": "QA expired code"},
                        )[0] not in (401, 403):
                            raise RuntimeError("A spent invitation was accepted")
                        (control / "change-address").touch()
                        wait_file(control / "reconnect-uri.txt")
                        reply = (control / "reconnect-uri.txt").read_bytes().strip()
                        moved = urllib.parse.parse_qs(
                            urllib.parse.urlparse(reply.decode("ascii")).query
                        )
                        new_port = int(moved["port"][0])
                        if (
                            moved.get("host") != ["10.0.2.2"]
                            or moved.get("pin") != query["pin"]
                            or new_port == port
                        ):
                            raise RuntimeError("Invalid synthetic relocation")
                        if (
                            fixture_request(
                                new_port, moved["pin"][0], "GET", "/v1/device", token_b
                            )[0]
                            != 200
                        ):
                            raise RuntimeError("Secondary device did not survive relocation")
                    else:
                        if (control / "inbox-count.txt").read_text(encoding="ascii").strip() != "1":
                            raise RuntimeError("Expected one handoff after the address change")
                        (control / "revoke-first").touch()
                        wait_file(control / "revoked")
                        if (
                            fixture_request(
                                new_port, moved["pin"][0], "GET", "/v1/device", token_b
                            )[0]
                            != 200
                        ):
                            raise RuntimeError("Revoking the first device affected the second")
                        reply = b"revoked"
                    call(
                        "shell",
                        "run-as",
                        PACKAGE,
                        "tee",
                        marker + ".tmp",
                        input=reply,
                        stdout=subprocess.DEVNULL,
                    )
                    call("shell", "run-as", PACKAGE, "mv", marker + ".tmp", marker + ".reply")
            result = instrument.result()
        output = result.stdout.decode("utf-8", errors="replace")
        print(output)
        if "OK (4 tests)" not in output or "FAILURES" in output or "INSTRUMENTATION_FAILED" in output:
            raise RuntimeError("Android device checks failed.")
        def local_check(target, count, *arguments):
            test = call("shell", "am", "instrument", "-w", "-e", "isolated", "true",
                        "-e", "class", f"{PACKAGE}.{target}", *arguments, runner,
                        capture_output=True, timeout=180)
            report = test.stdout.decode("utf-8", errors="replace")
            print(report)
            if f"OK ({count} test" not in report or "FAILURES" in report or "INSTRUMENTATION_FAILED" in report:
                raise RuntimeError(target + " failed")

        local_check("CardBookDeviceTest", 2)
        local_check("MeetingRecorderTest#recordingPlaybackConfirmedTextAndCorrectionsSurviveRecreate", 1)
        permission = "android.permission.RECORD_AUDIO"
        call("shell", "pm", "revoke", PACKAGE, permission)
        local_check("MeetingRecorderTest#microphoneDeniedStillAllowsPrivateNotes", 1, "-e", "mic", "denied")
        call("shell", "pm", "grant", PACKAGE, permission)
        local_check("MeetingRecorderTest#realVirtualMicStopsWhenDisplayLeavesAndNeverRestartsOnRotation",
                    1, "-e", "mic", "granted")
        if int(call("shell", "getprop", "ro.build.version.sdk", capture_output=True).stdout) >= 33:
            local_check("MeetingRecorderTest#platformRecognizerReceivesExactlySuppliedPcmAndAnIgnoringProviderFallsBack", 1)

    finally:
        call("reverse", "--remove", f"tcp:{port}", stdout=subprocess.DEVNULL)


if __name__ == "__main__":
    main()
