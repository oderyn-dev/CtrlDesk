#if os(iOS)
import AVFoundation
import Foundation
import Speech
import SwiftUI
import UIKit

@MainActor
final class MeetingRecorder: NSObject, ObservableObject, AVAudioPlayerDelegate {
    @Published private(set) var record = MeetingRecord() {
        didSet {
            if record.transcript != oldValue.transcript { summary = MeetingSummary.extract(record.transcript) }
        }
    }
    private(set) var summary = MeetingSummary.Candidates()
    @Published private(set) var draft = ""
    @Published private(set) var active: MeetingClip?
    @Published private(set) var requesting = false
    @Published private(set) var playing: UUID?
    @Published private(set) var partial = ""
    @Published private(set) var status = ""
    @Published private(set) var error = ""
    @Published private(set) var localSpeechReady = false
    @Published var language = "ko-KR" { didSet { refreshSpeechSupport() } }
    @Published var transcribe = true
    let archive: MeetingArchive
    private static weak var owner: MeetingRecorder?
    private var attempt: UUID?
    private var speechClip: UUID?
    private(set) var speechIssue: MeetingSpeechIssue?
    private var engine: AVAudioEngine?
    private var sink: MeetingAudioSink?
    private var player: AVAudioPlayer?
    private var observers: [NSObjectProtocol] = []
    private var originalIdleTimer: Bool?

    init(occurrence: MeetingOccurrence, root: URL? = nil) {
        archive = MeetingArchive(occurrence, root: root)
        super.init()
    }
    func load() {
        refreshSpeechSupport()
        do { record = try archive.recover(excluding: Self.owner?.active?.id); draft = record.draft }
        catch { self.error = "회의 기록을 열 수 없습니다. 기기의 잠금과 저장 공간을 확인하세요." }
    }
    func saveDraft(_ text: String) {
        draft = text
        do { try archive.saveDraft(text); record.draft = text }
        catch { self.error = "필기를 저장하지 못했습니다. 기기 저장 공간을 확인하세요." }
    }
    func refreshSpeechSupport() {
        let r = SFSpeechRecognizer(locale: Locale(identifier: language))
        localSpeechReady = r?.isAvailable == true && r?.supportsOnDeviceRecognition == true
    }
    static func speechAllowed(supported: Bool, available: Bool, authorized: Bool, requested: Bool) -> Bool {
        requested && supported && available && authorized
    }
    func start() {
        guard active == nil, !requesting else { return }
        if let owner = Self.owner, owner !== self {
            self.error = "다른 회의에서 녹음하고 있습니다. 그 녹음을 먼저 중지하세요."
            return
        }
        stopPlayback()
        let id = UUID()
        Self.owner = self; attempt = id; requesting = true; self.error = ""; partial = ""
        Task {
            let mic = await withCheckedContinuation { (continuation: CheckedContinuation<Bool, Never>) in
                AVAudioApplication.requestRecordPermission { continuation.resume(returning: $0) }
            }
            guard attempt == id else { return }
            guard mic else {
                cancelAttempt()
                status = "마이크 권한이 꺼져 있습니다. 설정에서 허용하거나 아래에 직접 필기하세요."
                return
            }
            let recognizer = transcribe ? SFSpeechRecognizer(locale: Locale(identifier: language)) : nil
            var permission = SFSpeechRecognizer.authorizationStatus()
            if transcribe, recognizer?.supportsOnDeviceRecognition == true, recognizer?.isAvailable == true, permission == .notDetermined {
                permission = await withCheckedContinuation { continuation in SFSpeechRecognizer.requestAuthorization { continuation.resume(returning: $0) } }
            }
            guard attempt == id else { return }
            let usable = Self.speechAllowed(supported: recognizer?.supportsOnDeviceRecognition == true,
                                            available: recognizer?.isAvailable == true, authorized: permission == .authorized, requested: transcribe)
            do {
                let session = AVAudioSession.sharedInstance()
                try session.setCategory(.record, mode: .measurement)
                try session.setActive(true)
                guard session.isInputAvailable else { throw MeetingFileError.invalidAudio }
                let engine = AVAudioEngine()
                let input = engine.inputNode, format = input.outputFormat(forBus: 0)
                guard format.channelCount > 0, format.sampleRate > 0 else { throw MeetingFileError.invalidAudio }
                self.engine = engine
                let sink = try openInput(format: format, recognizer: usable ? recognizer : nil)
                Self.attachMicrophone(input, format: format, sink: sink)
                engine.prepare()
                try engine.start()
                requesting = false
                status = usable ? "기기에서 전사 중" : transcribe ? "이 기기에서 선택한 언어의 전사를 사용할 수 없습니다. 녹음과 필기를 저장합니다." : "녹음과 직접 필기를 저장합니다."
            } catch {
                stop(interrupted: true)
                self.error = "녹음을 시작하지 못했습니다. 마이크 연결과 기기 저장 공간을 확인하세요."
            }
        }
    }
    private nonisolated static func attachMicrophone(_ node: AVAudioInputNode, format: AVAudioFormat, sink: MeetingAudioSink) {
        node.installTap(onBus: 0, bufferSize: 1024, format: format) { buffer, _ in sink.capture(buffer) }
    }
    func openInput(format: AVAudioFormat, recognizer: SFSpeechRecognizer?) throws -> MeetingAudioSink {
        guard active == nil, Self.owner == nil || Self.owner === self else { throw MeetingFileError.invalidAudio }
        Self.owner = self
        let clip = try archive.begin()
        active = clip; speechClip = clip.id; speechIssue = nil
        let archive = self.archive
        let sink = try MeetingAudioSink(url: archive.audioURL(clip.id), input: format, clip: clip.id, recognizer: recognizer, notify: { [weak self] update in
            DispatchQueue.main.async { Self.receive(update, clip: clip.id, archive: archive, screen: self) }
        }, fault: { [weak self] _ in
            DispatchQueue.main.async {
                guard self?.active?.id == clip.id else { return }
                self?.stop(interrupted: true)
                self?.error = "오디오 기록이 끊겨 저장한 부분까지 보관했습니다. 연결과 저장 공간을 확인하세요."
            }
        })
        self.sink = sink
        originalIdleTimer = UIApplication.shared.isIdleTimerDisabled
        UIApplication.shared.isIdleTimerDisabled = true
        beginObserving()
        return sink
    }
    // A final result is persisted even when the sheet has already gone away.
    static func receive(_ update: MeetingSpeechUpdate, clip: UUID, archive: MeetingArchive, screen: MeetingRecorder?) {
        switch update {
        case .partial(let words):
            if screen?.active?.id == clip { screen?.partial = words }
        case .status(let text):
            if screen?.active?.id == clip { screen?.status = text }
        case .unavailable(let issue):
            if screen?.speechClip == clip { screen?.speechIssue = issue; screen?.status = issue.message }
        case .final(let item):
            do {
                let saved = try archive.update { $0.addFinal(item) }
                screen?.record = saved
                if screen?.active?.id == clip { screen?.partial = "" }
            } catch { screen?.error = "확정한 발화를 저장하지 못했습니다. 원음을 확인하세요." }
        }
    }
    private func beginObserving() {
        let center = NotificationCenter.default
        let session = AVAudioSession.sharedInstance()
        observers.append(center.addObserver(forName: AVAudioSession.interruptionNotification, object: session, queue: .main) { [weak self] note in
            let value = (note.userInfo?[AVAudioSessionInterruptionTypeKey] as? NSNumber)?.uintValue
            if value == AVAudioSession.InterruptionType.began.rawValue { Task { @MainActor in self?.stop(interrupted: true) } }
        })
        observers.append(center.addObserver(forName: AVAudioSession.routeChangeNotification, object: session, queue: .main) { [weak self] note in
            let value = (note.userInfo?[AVAudioSessionRouteChangeReasonKey] as? NSNumber)?.uintValue
            if value == AVAudioSession.RouteChangeReason.oldDeviceUnavailable.rawValue { Task { @MainActor in self?.stop(interrupted: true) } }
        })
        observers.append(center.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: session, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.stop(interrupted: true) }
        })
    }
    private func cancelAttempt() {
        attempt = nil; requesting = false
        if Self.owner === self { Self.owner = nil }
    }
    func stop(interrupted: Bool = false) {
        guard requesting || active != nil else { return }
        observers.forEach { NotificationCenter.default.removeObserver($0) }; observers.removeAll()
        if let engine {
            engine.stop()
            if sink != nil { engine.inputNode.removeTap(onBus: 0) }
        }
        engine = nil
        if let originalIdleTimer {
            UIApplication.shared.isIdleTimerDisabled = originalIdleTimer
            self.originalIdleTimer = nil
        }
        let clip = active
        do {
            try sink?.close()
            if let clip { record = try archive.finish(clip.id, interrupted: interrupted) }
            if clip != nil { status = interrupted ? "녹음이 중단되어 그 시점까지 저장했습니다." : "녹음을 저장했습니다." }
        } catch { self.error = "녹음 저장을 마치지 못했습니다. 회의를 다시 열면 남은 음성을 복구합니다." }
        sink = nil; active = nil; partial = ""
        if Self.owner === self { try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation) }
        cancelAttempt()
    }
    func play(_ clip: MeetingClip) {
        guard active == nil, !requesting else { return }
        if playing == clip.id { stopPlayback(); return }
        guard Self.owner == nil else { self.error = "다른 회의에서 녹음 중입니다."; return }
        stopPlayback()
        do {
            let session = AVAudioSession.sharedInstance()
            try session.setCategory(.playback, mode: .spokenAudio); try session.setActive(true)
            let audio = try AVAudioPlayer(contentsOf: archive.audioURL(clip.id))
            audio.delegate = self
            guard audio.play() else { throw MeetingFileError.invalidAudio }
            player = audio; playing = clip.id
        } catch {
            try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
            self.error = "저장한 녹음을 재생할 수 없습니다."
        }
    }
    func stopPlayback() {
        guard player != nil else { return }
        player?.stop(); player = nil; playing = nil
        if Self.owner == nil { try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation) }
    }
    nonisolated func audioPlayerDidFinishPlaying(_ player: AVAudioPlayer, successfully flag: Bool) {
        Task { @MainActor in if self.player === player { self.stopPlayback() } }
    }
    func sendSelection(_ text: String, retry: UUID?, pc: String, session: UUID, model: CompanionModel) async throws {
        guard DeskHandoff.validText(text) else { throw DeskError.invalidInput }
        guard model.credential?.endpoint.pin == pc, model.credential?.session == session else { throw DeskError.staleEndpoint }
        let pending: MeetingShare
        if let saved = try archive.read().pendingShare {
            guard retry == saved.id, saved.text == text else { throw DeskError.conflict }
            pending = saved
        } else {
            guard retry == nil else { throw DeskError.conflict }
            pending = try archive.prepareShare(session: session, text: text)
        }
        record = try archive.read()
        guard pending.text == text else { throw DeskError.conflict }
        guard pending.canRetry(session: session) else { throw DeskError.retryExpired }
        try await model.sendSelectedText(pending.text, id: pending.id, session: session, pc: pc)
        record = try archive.finishShare(pending.id)
    }

    func clearSelection(_ id: UUID) {
        do { record = try archive.finishShare(id) }
        catch { self.error = "전송 상태를 바꾸지 못했습니다." }
    }
    func remove(_ clip: MeetingClip) {
        guard active?.id != clip.id else { return }
        if playing == clip.id { stopPlayback() }
        do { record = try archive.remove(clip.id); self.error = "" }
        catch { self.error = "이 녹음을 삭제하지 못했습니다." }
    }
    func leave() { stop(interrupted: true); stopPlayback() }
}
#endif
