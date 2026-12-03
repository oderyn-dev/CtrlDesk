#!/bin/bash
set -euo pipefail
device=$(xcrun simctl list devices available -j | python3 -c '
import json, sys
all_devices=json.load(sys.stdin)["devices"]
pads=[d["udid"] for runtime,devices in all_devices.items() if "iOS-" in runtime for d in devices if d.get("isAvailable") and "iPad" in d["name"]]
print(pads[0] if pads else "")')
if [[ -z "$device" ]]; then
    runtime=$(xcrun simctl list runtimes -j | python3 -c '
import json, sys
r=[i for i in json.load(sys.stdin)["runtimes"] if i.get("isAvailable") and ".iOS-" in i["identifier"]]
print(max(r,key=lambda i:tuple(map(int,i["version"].split("."))))["identifier"])')
    kind=$(xcrun simctl list devicetypes -j | python3 -c '
import json, sys
print(next(i["identifier"] for i in json.load(sys.stdin)["devicetypes"] if "iPad" in i["name"]))')
    device=$(xcrun simctl create "CtrlDesk iPad" "$kind" "$runtime")
fi
xcrun simctl bootstatus "$device" -b
echo "IPAD_UDID=$device" >> "$GITHUB_ENV"
