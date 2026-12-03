import AVFoundation
import Speech
import XCTest
import UIKit
@testable import CtrlDesk_iOS

@MainActor
final class MeetingRecordingTests: XCTestCase {
    private func makeRecorder(_ root: URL) -> MeetingRecorder {
        MeetingRecorder(occurrence: MeetingOccurrence(pc: "SyntheticPC", event: "QA-approval", title: "가상 설계 승인", day: "2026-12-03", time: "09:30"), root: root)
    }
    private func spokenFixture() throws -> AVAudioFile {
        let url = try XCTUnwrap(Bundle(for: MeetingRecordingTests.self).url(forResource: "synthetic-review-ko", withExtension: "wav"))
        return try AVAudioFile(forReading: url)
    }
    private func feed(_ file: AVAudioFile, sink: MeetingAudioSink) async throws {
        while file.framePosition < file.length {
            let buffer = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: 1_600))
            try file.read(into: buffer)
            guard buffer.frameLength > 0 else { break }
            sink.capture(buffer)
            try await Task.sleep(for: .milliseconds(20))
        }
    }
    func testExcerptKeepsKoreanCompositionAndCaretAcrossFastEdits() throws {
        let source = "도면을 승인했습니다."
        let input = MeetingExcerptInput(source)
        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let previousWindow = scene.windows.first(where: \.isKeyWindow)
        let window = UIWindow(windowScene: scene), controller = UIViewController(), view = UITextView()
        window.rootViewController = controller
        window.makeKeyAndVisible()
        defer { window.isHidden = true; previousWindow?.makeKeyAndVisible() }
        view.frame = CGRect(x: 0, y: 0, width: 400, height: 160)
        controller.view.addSubview(view)
        input.attach(view)
        XCTAssertTrue(view.becomeFirstResponder())
        XCTAssertEqual(view.text, source)
        input.clear()
        var expected = ""
        for character in "E-PLC.03 / 24.5 V / 12 mm" {
            view.insertText(String(character))
            expected.append(character)
            XCTAssertEqual(view.text, expected)
            XCTAssertEqual(input.text, expected)
            XCTAssertEqual(view.selectedRange, NSRange(location: expected.utf16.count, length: 0))
        }
        view.selectedRange = NSRange(location: 0, length: 0)
        view.setMarkedText("도", selectedRange: NSRange(location: 1, length: 0))
        view.setMarkedText("도면", selectedRange: NSRange(location: 2, length: 0))
        XCTAssertNotNil(view.markedTextRange)
        XCTAssertEqual(input.confirmed(), "도면" + expected)
        XCTAssertNil(view.markedTextRange)
        view.selectedRange = NSRange(location: 2, length: 0)
        view.insertText(" ")
        XCTAssertEqual(input.confirmed(), "도면 " + expected)
        XCTAssertEqual(source, "도면을 승인했습니다.")
    }
    func testSyntheticKoreanVoiceRecordsPlaysInterruptsRecoversAndDeletes() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let idle = UIApplication.shared.isIdleTimerDisabled
        UIApplication.shared.isIdleTimerDisabled = false
        defer { UIApplication.shared.isIdleTimerDisabled = idle }
        let recorder = makeRecorder(root), sample = try spokenFixture()
        recorder.load(); recorder.saveDraft("합성 회의 필기")
        let sink = try recorder.openInput(format: sample.processingFormat, recognizer: nil)
        let clip = try XCTUnwrap(recorder.active)
        XCTAssertTrue(UIApplication.shared.isIdleTimerDisabled)
        try await feed(sample, sink: sink)
        NotificationCenter.default.post(name: AVAudioSession.interruptionNotification, object: AVAudioSession.sharedInstance(),
                                        userInfo: [AVAudioSessionInterruptionTypeKey: NSNumber(value: AVAudioSession.InterruptionType.began.rawValue)])
        for _ in 0..<40 where recorder.active != nil { try await Task.sleep(for: .milliseconds(30)) }
        XCTAssertNil(recorder.active)
        XCTAssertFalse(UIApplication.shared.isIdleTimerDisabled)
        let restored = makeRecorder(root); restored.load()
        XCTAssertEqual(restored.draft, "합성 회의 필기")
        let completed = try XCTUnwrap(restored.record.clips.first)
        XCTAssertEqual(completed.id, clip.id); XCTAssertTrue(completed.interrupted)
        XCTAssertEqual(completed.seconds, Double(sample.length) / sample.processingFormat.sampleRate, accuracy: 0.03)
        let path = restored.archive.audioURL(clip.id)
        func protection(of url: URL) throws -> String? {
            let value = try FileManager.default.attributesOfItem(atPath: url.path)[.protectionKey]
            return (value as? FileProtectionType)?.rawValue ?? (value as? String)
        }
        let actual = try protection(of: path)
        #if targetEnvironment(simulator)
        let control = root.appendingPathComponent("protected-reference.dat")
        try Data([1]).write(to: control, options: [.atomic, .completeFileProtection])
        if actual != FileProtectionType.complete.rawValue {
            XCTAssertEqual(actual, try protection(of: control), "Compare with an independent system-protected file on this runtime.")
            print("Simulator omits the physical Class A protection value for both the WAV and the system reference.")
        }
        #else
        XCTAssertEqual(actual, FileProtectionType.complete.rawValue)
        #endif
        let attributes = try FileManager.default.attributesOfItem(atPath: path.path)
        XCTAssertEqual((attributes[.posixPermissions] as? NSNumber)?.intValue, 0o600)
        XCTAssertEqual(try restored.archive.folder.resourceValues(forKeys: [.isExcludedFromBackupKey]).isExcludedFromBackup, true)
        XCTAssertTrue(restored.record.transcript.isEmpty)
        restored.play(completed); XCTAssertEqual(restored.playing, clip.id, restored.error)
        restored.stopPlayback(); XCTAssertNil(restored.playing)
        restored.remove(completed); XCTAssertFalse(FileManager.default.fileExists(atPath: path.path))
        XCTAssertEqual(restored.record.draft, "합성 회의 필기")
    }

    func testNativeMeetingReceivesPartialsOnceAndKeepsFinalsAfterTheViewCloses() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let recorder = makeRecorder(root), sample = try spokenFixture()
        let idle = UIApplication.shared.isIdleTimerDisabled
        UIApplication.shared.isIdleTimerDisabled = true
        defer { UIApplication.shared.isIdleTimerDisabled = idle }
        let sink = try recorder.openInput(format: sample.processingFormat, recognizer: nil)
        let clip = try XCTUnwrap(recorder.active).id
        try await feed(sample, sink: sink)
        let words = MeetingUtterance(id: UUID(), clip: clip, offset: 0, text: "B안으로 결정했습니다. 내일까지 도면을 보내겠습니다.")
        func send(_ update: MeetingSpeechUpdate) {
            MeetingRecorder.receive(update, clip: clip, archive: recorder.archive, screen: recorder)
        }
        send(.partial("A안으로 결정")); send(.partial("B안으로 결정"))
        XCTAssertEqual(recorder.partial, "B안으로 결정"); XCTAssertTrue(recorder.summary.decisions.isEmpty)
        send(.final(words)); send(.final(words))
        XCTAssertEqual(recorder.record.transcript.count, 1)
        XCTAssertEqual(recorder.summary.decisions, ["B안으로 결정했습니다."])
        XCTAssertEqual(recorder.summary.actions, ["내일까지 도면을 보내겠습니다."])
        XCTAssertTrue(recorder.partial.isEmpty)
        recorder.leave()
        XCTAssertTrue(UIApplication.shared.isIdleTimerDisabled, "Closing the sheet must restore the preexisting idle timer setting.")
        let late = MeetingUtterance(id: UUID(), clip: clip, offset: 4, text: "현장 설계 기준이 변경되었습니다.")
        MeetingRecorder.receive(.final(late), clip: clip, archive: recorder.archive, screen: nil)
        let reopened = makeRecorder(root); reopened.load()
        XCTAssertEqual(reopened.record.transcript.map(\.text), [words.text, late.text])
        XCTAssertEqual(reopened.summary.topics, [late.text])
    }

    func testDeniedMicrophoneKeepsOnlyManualNotesAndSpeechGateRequiresAllConditions() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let recorder = makeRecorder(root)
        XCTAssertFalse(MeetingRecorder.speechAllowed(supported: false, available: true, authorized: true, requested: true))
        XCTAssertFalse(MeetingRecorder.speechAllowed(supported: true, available: false, authorized: true, requested: true))
        XCTAssertFalse(MeetingRecorder.speechAllowed(supported: true, available: true, authorized: false, requested: true))
        XCTAssertFalse(MeetingRecorder.speechAllowed(supported: true, available: true, authorized: true, requested: false))
        XCTAssertEqual(AVAudioApplication.shared.recordPermission, .denied, "This case runs after simctl privacy revoke microphone on the disposable simulator.")
        recorder.start()
        for _ in 0..<60 where recorder.requesting { try await Task.sleep(for: .milliseconds(35)) }
        XCTAssertNil(recorder.active)
        XCTAssertTrue(recorder.status.contains("마이크 권한"), recorder.status)
        recorder.saveDraft("마이크 없이 직접 필기")
        let reopened = makeRecorder(root); reopened.load()
        XCTAssertEqual(reopened.record.draft, "마이크 없이 직접 필기"); XCTAssertTrue(reopened.record.clips.isEmpty)
    }

    func testInstalledKoreanSpeechModelOnRecordedSpeechWhenAvailable() async throws {
        guard let r = SFSpeechRecognizer(locale: Locale(identifier: "ko-KR")), r.isAvailable, r.supportsOnDeviceRecognition, SFSpeechRecognizer.authorizationStatus() == .authorized else {
            throw XCTSkip("Hosted simulator lacks an authorized on-device ko-KR model. No cloud substitution is allowed.")
        }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let recorder = makeRecorder(root), sample = try spokenFixture()
        let sink = try recorder.openInput(format: sample.processingFormat, recognizer: r)
        try await feed(sample, sink: sink); recorder.stop()
        for _ in 0..<100 where recorder.record.transcript.isEmpty { try await Task.sleep(for: .milliseconds(75)) }
        if let issue = recorder.speechIssue, [.assetsMissing, .systemDisabled, .permission].contains(issue) {
            throw XCTSkip("Apple reports an unavailable local recognizer on this simulator: \(issue.message)")
        }
        let words = recorder.record.transcript.map(\.text).joined()
        XCTAssertTrue(words.contains("도면") || words.contains("검토") || words.contains("승인"), "Supported local model did not recognize the synthetic Korean voice.")
    }
}
