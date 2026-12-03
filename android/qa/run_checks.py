"""Run CtrlDesk's device tests on a named, disposable Android emulator."""
import argparse
import os
from pathlib import Path
import re
import subprocess
import time
import urllib.parse

PROJECT = Path(__file__).resolve().parents[1]
PACKAGE = "dev.oderyn.ctrldesk"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--serial", required=True)
    parser.add_argument("--link-file", type=Path, required=True)
    parser.add_argument("--adb", default="adb")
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
        result = call("shell", "am", "instrument", "-w", "-e", "isolated", "true",
                      f"{PACKAGE}.test/androidx.test.runner.AndroidJUnitRunner", capture_output=True, timeout=180)
        output = result.stdout.decode("utf-8", errors="replace")
        print(output)
        if "OK (4 tests)" not in output or "FAILURES" in output or "INSTRUMENTATION_FAILED" in output:
            raise RuntimeError("Android device checks failed.")
    finally:
        call("reverse", "--remove", f"tcp:{port}", stdout=subprocess.DEVNULL)


if __name__ == "__main__":
    main()
