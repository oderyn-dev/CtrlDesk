import AVFoundation
import Foundation
import Speech

enum MeetingSpeechIssue: Equatable {
    case assetsMissing, systemDisabled, permission, service

    init(_ error: NSError) {
        switch (error.domain, error.code) {
        case ("kLSRErrorDomain", 102): self = .assetsMissing
        case ("kLSRErrorDomain", 201): self = .systemDisabled
        case ("kAFAssistantErrorDomain", 1700): self = .permission
        default: self = .service
        }
    }
    var message: String {
        switch self {
        case .assetsMissing: return "기기에 이 언어의 음성 모델이 설치되어 있지 않습니다. 원음과 필기는 저장합니다."
        case .systemDisabled: return "기기 설정에서 받아쓰기를 사용할 수 없습니다. 원음과 필기는 저장합니다."
        case .permission: return "음성 인식 권한이 꺼져 있습니다. 원음과 필기는 저장합니다."
        case .service: return "기기 내 전사가 중단됐습니다. 저장한 녹음과 필기를 확인하세요."
        }
    }
}

enum MeetingSpeechUpdate {
    case partial(String)
    case final(MeetingUtterance)
    case status(String)
    case unavailable(MeetingSpeechIssue)
}

// All recognizer state is confined to the same serial queue that receives captured audio.
private final class MeetingSpeech {
    let queue: DispatchQueue
    let recognizer: SFSpeechRecognizer
    let clip: UUID
    let notify: (MeetingSpeechUpdate) -> Void
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var task: SFSpeechRecognitionTask?
    private var segment = UUID(), offset = 0.0, length = 0.0, quiet = 0.0
    private var awaiting = false, stopped = false, unavailable = false
    private var waiting: [(AVAudioPCMBuffer, Bool)] = []

    init(queue: DispatchQueue, recognizer: SFSpeechRecognizer, clip: UUID, notify: @escaping (MeetingSpeechUpdate) -> Void) {
        self.queue = queue; self.recognizer = recognizer; self.clip = clip; self.notify = notify
    }
    private func begin() {
        guard recognizer.supportsOnDeviceRecognition, recognizer.isAvailable,
              SFSpeechRecognizer.authorizationStatus() == .authorized else {
            unavailable = true
            notify(.status("기기 내 전사를 사용할 수 없습니다. 녹음과 필기는 계속됩니다."))
            return
        }
        let next = SFSpeechAudioBufferRecognitionRequest()
        next.requiresOnDeviceRecognition = true
        next.shouldReportPartialResults = true
        next.taskHint = .dictation
        next.addsPunctuation = true
        request = next
        segment = UUID()
        let id = segment
        task = recognizer.recognitionTask(with: next) { [weak self] result, error in
            guard let self else { return }
            self.queue.async {
                guard self.segment == id, !self.unavailable, self.request != nil else { return }
                if let result {
                    let words = result.bestTranscription.formattedString
                    if result.isFinal {
                        if !words.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                            self.notify(.final(MeetingUtterance(id: id, clip: self.clip, offset: self.offset, text: words)))
                        }
                        self.advance()
                        return
                    }
                    self.notify(.partial(words))
                }
                if let error {
                    let ns = error as NSError
                    if ns.domain == "kAFAssistantErrorDomain" && ns.code == 1110 {
                        self.advance()  // Silence can end a recognition request.
                    } else {
                        self.unavailable = true
                        self.clear()
                        self.waiting.removeAll()
                        self.notify(.partial(""))
                        self.notify(.unavailable(MeetingSpeechIssue(ns)))
                    }
                }
            }
        }
    }
    func append(_ audio: AVAudioPCMBuffer, silent: Bool) {
        guard !unavailable, !stopped else { return }
        if awaiting {
            waiting.append((audio, silent))
            return
        }
        if request == nil { begin() }
        guard let request else { return }
        request.append(audio)
        let elapsed = Double(audio.frameLength) / audio.format.sampleRate
        length += elapsed
        quiet = silent ? quiet + elapsed : 0
        if (length >= 5 && quiet >= 0.75) || length >= 35 { finishSegment() }
    }
    private func finishSegment() {
        guard !awaiting, let request else { return }
        awaiting = true
        request.endAudio()
        let id = segment
        queue.asyncAfter(deadline: .now() + 6) { [weak self] in
            guard let self, self.segment == id, self.awaiting else { return }
            self.task?.cancel()
            self.notify(.status("일부 발화를 확정하지 못했습니다. 원음에서 확인할 수 있습니다."))
            self.advance()
        }
    }
    private func clear() {
        segment = UUID(); request = nil; task = nil; awaiting = false
        offset += length; length = 0; quiet = 0
    }
    private func advance() {
        clear(); notify(.partial(""))
        let buffered = waiting
        waiting.removeAll(keepingCapacity: true)
        let finishing = stopped
        stopped = false
        for (audio, silent) in buffered { append(audio, silent: silent) }
        stopped = finishing
        if finishing { finishSegment() }
    }
    func end() { stopped = true; finishSegment() }
    func cancel() { unavailable = true; task?.cancel(); waiting.removeAll(); clear() }
}

final class MeetingAudioSink {
    private let queue = DispatchQueue(label: "ctrldesk.meeting.audio", qos: .userInitiated)
    private let slots = DispatchSemaphore(value: 48)
    private let converter: AVAudioConverter
    private let format: AVAudioFormat
    private let file: FileHandle
    private let fault: (Error) -> Void
    private var speech: MeetingSpeech?
    private var closed = false, failed = false, payload = 0
    private let faultLock = NSLock()
    private var signalled = false

    init(url: URL, input: AVAudioFormat, clip: UUID, recognizer: SFSpeechRecognizer?,
         notify: @escaping (MeetingSpeechUpdate) -> Void, fault: @escaping (Error) -> Void) throws {
        guard input.sampleRate > 0, input.channelCount > 0,
              let format = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: Double(MeetingWave.rate), channels: 1, interleaved: true),
              let converter = AVAudioConverter(from: input, to: format) else { throw MeetingFileError.invalidAudio }
        self.converter = converter; self.format = format; self.fault = fault
        self.file = try FileHandle(forWritingTo: url)
        try file.seekToEnd()
        if let recognizer { speech = MeetingSpeech(queue: queue, recognizer: recognizer, clip: clip, notify: notify) }
    }

    private func report(_ error: Error) {
        faultLock.lock(); let report = !signalled; signalled = true; faultLock.unlock()
        if report { fault(error) }
    }
    func capture(_ buffer: AVAudioPCMBuffer) {
        guard slots.wait(timeout: .now()) == .success else { report(MeetingFileError.invalidAudio); return }
        guard let copy = AVAudioPCMBuffer(pcmFormat: buffer.format, frameCapacity: buffer.frameLength) else {
            slots.signal(); report(MeetingFileError.invalidAudio); return
        }
        copy.frameLength = buffer.frameLength
        let src = UnsafeMutableAudioBufferListPointer(UnsafeMutablePointer(mutating: buffer.audioBufferList))
        let dest = UnsafeMutableAudioBufferListPointer(copy.mutableAudioBufferList)
        for i in 0..<src.count {
            if let from = src[i].mData, let to = dest[i].mData { memcpy(to, from, Int(src[i].mDataByteSize)) }
        }
        queue.async {
            defer { self.slots.signal() }
            guard !self.closed, !self.failed else { return }
            do { try self.write(copy) }
            catch { self.failed = true; self.report(error) }
        }
    }
    private func write(_ input: AVAudioPCMBuffer) throws {
        let frames = AVAudioFrameCount(ceil(Double(input.frameLength) * format.sampleRate / input.format.sampleRate)) + 64
        guard let output = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames) else { throw MeetingFileError.invalidAudio }
        var supplied = false, error: NSError?
        let status = converter.convert(to: output, error: &error) { _, state in
            if supplied { state.pointee = .noDataNow; return nil }
            supplied = true; state.pointee = .haveData; return input
        }
        if let error { throw error }
        guard status != .error else { throw MeetingFileError.invalidAudio }
        guard output.frameLength > 0, let pcm = output.int16ChannelData?[0] else { return }
        let count = Int(output.frameLength), size = count * 2
        guard payload + size <= Int(UInt32.max) - 36 else { throw MeetingFileError.tooLong }
        try file.write(contentsOf: Data(bytes: pcm, count: size))
        payload += size
        if let speech {
            let loud = stride(from: 0, to: count, by: 6).contains { abs(Int(pcm[$0])) > 290 }
            speech.append(input, silent: !loud)
        }
    }
    func close() throws {
        try queue.sync {
            guard !closed else { return }
            closed = true
            if let speech {
                speech.end()
                // Allow the recognizer to deliver its final result after the screen closes.
                queue.asyncAfter(deadline: .now() + 13) { self.speech?.cancel(); self.speech = nil }
            }
            defer { try? file.close() }
            try file.seek(toOffset: 0); try file.write(contentsOf: MeetingWave.header(payload: payload))
            try file.synchronize()
        }
    }
}
