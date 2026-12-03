#!/bin/bash
# Run against a fresh simulator. All notes and pairing credentials belong to the local test fixture.
set -euo pipefail
device="$IPAD_UDID"
fixture="$RUNNER_TEMP/meeting-pc"
out="$RUNNER_TEMP/meeting-evidence"
mkdir -p "$fixture" "$out/screens"
python3 TestSupport/mock_pc.py "$fixture" --ipad > "$RUNNER_TEMP/meeting-pc.log" 2>&1 &
pid=$!
trap 'kill "$pid" 2>/dev/null || true' EXIT
for n in {1..300}; do test ! -s "$fixture/ready.json" || break; kill -0 "$pid"; sleep 0.1; done
python3 - "$fixture/ready.json" > UITests/pc-link.txt <<'PY'
import json, sys
configuration = json.load(open(sys.argv[1]))
print("ctrldesk://pair?host=127.0.0.1&port={port}&pin={pin}&code=a-test-grant-123456".format(**configuration))
PY
project=(-project CtrlDesk.xcodeproj -scheme CtrlDesk-iOS -configuration Debug -destination "id=$device"
         -derivedDataPath "$RUNNER_TEMP/ios" -parallel-testing-enabled NO CODE_SIGN_IDENTITY=-)
xcodebuild "${project[@]}" build-for-testing
app_id=dev.oderyn.ctrldesk.companion
xcrun simctl install "$device" "$RUNNER_TEMP/ios/Build/Products/Debug-iphonesimulator/CtrlDesk-iOS.app"
xcodebuild "${project[@]}" -only-testing:CtrlDesk-MeetingTests/MeetingRecordingTests/testExcerptKeepsKoreanCompositionAndCaretAcrossFastEdits -resultBundlePath "$out/input.xcresult" test-without-building
xcrun simctl terminate "$device" "$app_id" || true
container=$(xcrun simctl get_app_container "$device" "$app_id" data)
xcrun swiftc -target "$(uname -m)-apple-macosx14.0" -parse-as-library App/Meetings/MeetingRecord.swift App/Meetings/MeetingAudio.swift TestSupport/seed-meeting.swift -o "$RUNNER_TEMP/seed-meeting"
"$RUNNER_TEMP/seed-meeting" "$fixture/ready.json" "$container" "$PWD/SimulatorTests/synthetic-review-ko.wav"
status=0
xcodebuild "${project[@]}" -only-testing:CtrlDesk-AppUITests/MeetingUITests -resultBundlePath "$out/meeting.xcresult" test-without-building || status=$?
xcrun xcresulttool export attachments --path "$out/meeting.xcresult" --output-path "$out/screens"
test "$status" -eq 0
python3 - "$fixture/ordinary-receipts.jsonl" "$out/screens/selected-text-fixture.json" <<'PY'
from collections import Counter
import json, pathlib, sys, uuid
attempts = [json.loads(line) for line in pathlib.Path(sys.argv[1]).read_text().splitlines()]
expected = "Review QA note - shared"
counts = Counter(item["text"] for item in attempts)
assert counts == Counter(["Retained pending QA", expected]), f"Unexpected synthetic receipts: {counts!r}"
selected = next(item for item in attempts if item["text"] == expected)
assert str(uuid.UUID(selected["id"])) == selected["id"].lower()
pathlib.Path(sys.argv[2]).write_text(json.dumps(selected))
print("Confirmed exactly the edited text arrived once. No canceled preview was received.")
PY
