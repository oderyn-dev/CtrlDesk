import AVFoundation
import Foundation
import XCTest
@testable import CtrlDeskMeetings

final class MeetingTests: XCTestCase {
    private func occurrence(_ day: String = "2026-12-03", pc: String = "synthetic PC", title: String = "가상 설계 검토") -> MeetingOccurrence {
        MeetingOccurrence(pc: pc, event: "recurring/calendar:../fixture", title: title, day: day, time: "09:30")
    }

    func testMeetingIsScopedByPCEventAndOccurrenceAndRenamingKeepsNotes() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let first = MeetingArchive(occurrence(), root: root)
        try first.update { $0.draft = "합성 회의 필기" }
        let renamed = MeetingArchive(occurrence(title: "도면 승인 회의"), root: root)
        XCTAssertEqual(try renamed.recover().draft, "합성 회의 필기")
        XCTAssertEqual(try MeetingArchive(occurrence("2026-12-10"), root: root).read(), MeetingRecord())
        XCTAssertEqual(try MeetingArchive(occurrence(pc: "another test PC"), root: root).read(), MeetingRecord())
        XCTAssertEqual(first.folder.lastPathComponent.count, 64)
        XCTAssertEqual(try first.folder.resourceValues(forKeys: [.isExcludedFromBackupKey]).isExcludedFromBackup, true)
    }

    func testOnlyFinalUtterancesUpdateExtractedSummaryAndReplayIsIdempotent() {
        let clip = MeetingClip(id: UUID(), created: Date()), id = UUID()
        var record = MeetingRecord()
        record.clips = [clip]
        let final = MeetingUtterance(id: id, clip: clip.id, offset: 1, text: "B안으로 결정했습니다. 내일까지 도면을 공유하겠습니다.")
        let partial: MeetingSpeechUpdate = .partial("A안으로 결정")
        let updates: [MeetingSpeechUpdate] = [partial, .partial("B안으로 결정"), .final(final), .final(final),
            .final(MeetingUtterance(id: UUID(), clip: clip.id, offset: 6, text: "아직 확정하지 않았습니다. 승인할까요?"))]
        for update in updates { if case .final(let item) = update { record.addFinal(item) } }
        XCTAssertEqual(record.transcript.count, 2)
        let notes = MeetingSummary.extract(record.transcript)
        XCTAssertEqual(notes.decisions, ["B안으로 결정했습니다."])
        XCTAssertEqual(notes.actions, ["내일까지 도면을 공유하겠습니다."])
    }

    func testGeneralDiscussionShowsThreeQuotedSentencesInSpokenOrder() {
        let clip = UUID()
        let words = ["안녕하세요. 첫 번째 도면의 기준 전압은 5.5V입니다.", "고객 사양의 변경 이력이 없습니다.", "고객 사양의 변경 이력이 없습니다.", "감사합니다. 현장 시험 결과와 기존 설계가 다릅니다.", "다음 참석자는 누구인가요?"]
        let spoken = words.enumerated().map { MeetingUtterance(id: UUID(), clip: clip, offset: Double($0.offset), text: $0.element) }
        let summary = MeetingSummary.extract(spoken)
        XCTAssertEqual(summary.topics, ["첫 번째 도면의 기준 전압은 5.5V입니다.", "고객 사양의 변경 이력이 없습니다.", "현장 시험 결과와 기존 설계가 다릅니다."])
        XCTAssertTrue(summary.decisions.isEmpty); XCTAssertTrue(summary.actions.isEmpty)
    }

    func testDesignCodesDecimalsAndSentenceStopsStayInTheQuotedSource() {
        let sentences = ["E-PLC.03 도면 간격은 12 mm입니다.", "X10.2 기준 전압은 24.5 V입니다.", "R3.A 현장 시험은 내일입니다."]
        func topics(_ input: String) -> [String] {
            let item = MeetingUtterance(id: UUID(), clip: UUID(), offset: 0, text: input)
            return MeetingSummary.extract([item]).topics
        }
        XCTAssertEqual(topics(sentences.joined(separator: " ")), sentences)
        XCTAssertEqual(topics("Linked R3.A.Next meeting begins at noon!"), ["Linked R3.A.", "Next meeting begins at noon!"])
        XCTAssertEqual(topics("도면 PLC.03은 2차 변경입니다. 현장 기준은 12.75 mm입니다."), ["도면 PLC.03은 2차 변경입니다.", "현장 기준은 12.75 mm입니다."])
    }

    func testSelectedTextOutboxIsIsolatedPersistentAndRetriedWithTheSameID() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = MeetingArchive(occurrence(), root: root), session = UUID()
        try store.saveDraft("회의 원문")
        let first = try store.prepareShare(session: session, text: "선택하여 수정한 글")
        XCTAssertEqual(try store.prepareShare(session: session, text: "다른 선택"), first)
        XCTAssertEqual(try store.recover().pendingShare, first)
        XCTAssertTrue(first.canRetry(session: session)); XCTAssertFalse(first.canRetry(session: UUID()))
        XCTAssertFalse(first.canRetry(session: session, now: first.firstAttempt.addingTimeInterval(23 * 3_600)))
        XCTAssertFalse(first.canRetry(session: session, now: first.firstAttempt.addingTimeInterval(-1)))
        XCTAssertEqual(try store.finishShare(UUID()).pendingShare, first)
        XCTAssertNil(try store.finishShare(first.id).pendingShare)
        XCTAssertEqual(try store.read().draft, "회의 원문")
    }

    func testSyntheticAudioUsesRealConverterFilePlaybackRecoveryAndDeletion() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let archive = MeetingArchive(occurrence(), root: root)
        let clip = try archive.begin()
        let stereo = try XCTUnwrap(AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2))
        let url = archive.audioURL(clip.id)
        let sink = try MeetingAudioSink(url: url, input: stereo, clip: clip.id, recognizer: nil,
                                        notify: { _ in XCTFail("No recognizer selected") }, fault: { XCTFail("Audio write failed \($0)") })
        for start in stride(from: 0, to: 48_000, by: 2_400) {
            let b = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: stereo, frameCapacity: 2_400))
            b.frameLength = 2_400
            let channels = try XCTUnwrap(b.floatChannelData)
            for frame in 0..<2_400 {
                let sample = Float(sin(2 * Double.pi * 440 * Double(start+frame) / 48_000) * 0.3)
                channels[0][frame] = sample; channels[1][frame] = sample
            }
            sink.capture(b)
        }
        try sink.close()
        let sound = try AVAudioFile(forReading: url)
        XCTAssertEqual(sound.fileFormat.sampleRate, 16_000)
        XCTAssertEqual(sound.fileFormat.channelCount, 1)
        XCTAssertGreaterThan(sound.length, 15_800)
        let out = try XCTUnwrap(AVAudioPCMBuffer(pcmFormat: sound.processingFormat, frameCapacity: 500))
        try sound.read(into: out)
        XCTAssertTrue((0..<Int(out.frameLength)).contains { abs(out.floatChannelData![0][$0]) > 0.05 })
        // The microphone process can vanish before normal WAV length finalization.
        let broken = try FileHandle(forUpdating: url)
        try broken.write(contentsOf: MeetingWave.header(payload: 0)); try broken.close()
        try archive.update { $0.draft = "합성 복구 메모" }
        let restored = try archive.recover()
        XCTAssertEqual(restored.clips.count,1)
        XCTAssertTrue(restored.clips[0].interrupted)
        XCTAssertEqual(restored.clips[0].seconds, 1, accuracy: 0.03)
        XCTAssertGreaterThan(try AVAudioFile(forReading: url).length,15_800)
        let blank = try archive.begin()
        XCTAssertEqual(try archive.recover().clips.map(\.id), [clip.id])
        XCTAssertFalse(FileManager.default.fileExists(atPath: archive.audioURL(blank.id).path))
        let deleted = try archive.remove(clip.id)
        XCTAssertTrue(deleted.clips.isEmpty); XCTAssertEqual(deleted.draft, "합성 복구 메모")
        XCTAssertFalse(FileManager.default.fileExists(atPath: url.path))
    }
}
