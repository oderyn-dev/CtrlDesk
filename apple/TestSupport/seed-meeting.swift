import AVFoundation
import Foundation

// Runs only on the hosted Mac against the disposable iPad simulator's private app sandbox.
@main
struct SeedMeeting {
    struct Fixture: Decodable { let pin, meetingDay: String }
    static func main() throws {
        let args = CommandLine.arguments
        guard args.count == 4 else { throw NSError(domain: "MeetingFixture", code: 1) }
        let container = URL(fileURLWithPath: args[2], isDirectory: true).standardizedFileURL.resolvingSymlinksInPath()
        guard container.path.contains("/CoreSimulator/Devices/"),
              container.path.contains("/data/Containers/Data/Application/"),
              UUID(uuidString: container.lastPathComponent) != nil else { throw NSError(domain: "MeetingFixture", code: 2) }
        let descriptor = try JSONDecoder().decode(Fixture.self, from: Data(contentsOf: URL(fileURLWithPath: args[1])))
        let occurrence = MeetingOccurrence(pc: descriptor.pin, event: "demo-0", title: "가상 설계 검토", day: descriptor.meetingDay, time: "09:30")
        let store = MeetingArchive(occurrence, root: container.appendingPathComponent("Library/Application Support"))
        guard try store.read() == MeetingRecord() else { throw NSError(domain: "MeetingFixture", code: 3) }
        let source = try AVAudioFile(forReading: URL(fileURLWithPath: args[3]))
        let clip = try store.begin()
        let sink = try MeetingAudioSink(url: store.audioURL(clip.id), input: source.processingFormat, clip: clip.id,
                                        recognizer: nil, notify: { _ in }, fault: { _ in fatalError("Synthetic WAV capture failed") })
        while source.framePosition < source.length {
            guard let buffer = AVAudioPCMBuffer(pcmFormat: source.processingFormat, frameCapacity: 16_000) else { throw MeetingFileError.invalidAudio }
            try source.read(into: buffer); sink.capture(buffer)
        }
        try sink.close()
        try store.finish(clip.id, interrupted: false)
        let lines = ["현장 설계 기준이 변경되었습니다.", "도면을 승인했습니다.", "내일까지 검토 결과를 보내겠습니다."]
        try store.update { record in
            for (index, quote) in lines.enumerated() {
                record.addFinal(MeetingUtterance(id: UUID(), clip: clip.id, offset: Double(index) * 3, text: quote))
            }
        }
        print("Seeded one synthetic iPad meeting with three known final utterances and matching generated speech.")
    }
}
