import CryptoKit
import Foundation

struct MeetingOccurrence: Identifiable, Hashable {
    let id: String
    let pc: String
    let title: String
    let day: String
    let time: String

    init(pc: String, event: String, title: String, day: String, time: String) {
        // Length prefixes also isolate unrelated calendars that reuse an event ID.
        let value = [pc, event, day].map { "\($0.utf8.count):\($0)" }.joined()
        id = SHA256.hash(data: Data(value.utf8)).map { String(format: "%02x", $0) }.joined()
        self.pc = pc
        self.title = title
        self.day = day
        self.time = time
    }
}

struct MeetingClip: Codable, Identifiable, Equatable {
    let id: UUID
    let created: Date
    var seconds: Double = 0
    var open = true
    var interrupted = false
}

struct MeetingUtterance: Codable, Identifiable, Equatable {
    let id: UUID
    let clip: UUID
    let offset: Double
    let text: String
}

struct MeetingShare: Codable, Equatable, Identifiable {
    let id: UUID
    let session: UUID
    let text: String
    let firstAttempt: Date

    func canRetry(session: UUID, now: Date = Date()) -> Bool {
        let elapsed = now.timeIntervalSince(firstAttempt)
        return self.session == session && elapsed >= 0 && elapsed < 23 * 3_600
    }
}

struct MeetingRecord: Codable, Equatable {
    var draft = ""
    var pendingShare: MeetingShare?
    var clips: [MeetingClip] = []
    var transcript: [MeetingUtterance] = []

    mutating func addFinal(_ item: MeetingUtterance) {
        guard !item.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              clips.contains(where: { $0.id == item.clip }),
              !transcript.contains(where: { $0.id == item.id }) else { return }
        transcript.append(item)
        let order = Dictionary(uniqueKeysWithValues: clips.enumerated().map { ($0.element.id, $0.offset) })
        transcript.sort { left, right in
            let l = order[left.clip, default: 0], r = order[right.clip, default: 0]
            return l == r ? left.offset < right.offset : l < r
        }
    }
}

enum MeetingSummary {
    struct Candidates { var topics: [String] = []; var decisions: [String] = []; var actions: [String] = [] }

    private static func isInternalPeriod(_ words: String, at dot: String.Index, prefix: String) -> Bool {
        let next = words.index(after: dot)
        guard dot > words.startIndex, next < words.endIndex else { return false }
        let before = words[words.index(before: dot)], after = words[next]
        if before.isNumber && after.isNumber { return true }
        func identifier(_ c: Character) -> Bool {
            c.isASCII && (c.isLetter || c.isNumber || c == "-" || c == "_")
        }
        guard identifier(before), identifier(after) else { return false }
        let left = prefix.dropLast().reversed().prefix { identifier($0) || $0 == "." }
        guard left.contains(where: { $0.isLetter }) else { return false }
        let right = words[next...].prefix(while: identifier)
        let equipmentPrefix = left.contains { $0.isNumber || $0 == "-" || $0 == "_" } ||
            (after.isNumber && left.allSatisfy { !$0.isLetter || $0.isUppercase })
        let equipmentSuffix = after.isNumber || right.contains(where: { $0.isNumber }) ||
            right.allSatisfy { !$0.isLetter || $0.isUppercase }
        return equipmentPrefix && equipmentSuffix
    }

    private static func sentences(_ words: String) -> [String] {
        var text = "", parts: [String] = []
        func flush() {
            let clean = text.trimmingCharacters(in: .whitespacesAndNewlines)
            if !clean.isEmpty { parts.append(clean) }
            text = ""
        }
        for i in words.indices {
            let c = words[i]
            if c.isNewline { flush(); continue }
            text.append(c)
            if ".!?。！？".contains(c) {
                let next = words.index(after: i)
                if c == ".", isInternalPeriod(words, at: i, prefix: text) { continue }
                if next == words.endIndex || !".!?。！？".contains(words[next]) { flush() }
            }
        }
        flush()
        return parts
    }
    static func extract(_ transcript: [MeetingUtterance]) -> Candidates {
        var seen = Set<String>(), result = Candidates()
        var general: [(order: Int, score: Int, quote: String)] = []
        let greetings = ["안녕하세요", "수고하셨습니다", "감사합니다", "알겠습니다", "반갑습니다", "네", "맞습니다", "hello", "thank you", "good morning", "xin chào", "cảm ơn"]
        let subjects = ["설계", "사양", "도면", "일정", "현장", "변경", "납기", "승인", "검토", "고객", "이슈", "시험", "문제", "원인", "비용", "project", "drawing", "schedule", "requirement", "deadline", "bản vẽ", "tiến độ"]
        let decision = ["하기로", "로 결정", "로 확정", "결정했", "결정합", "확정했", "확정합", "승인했", "승인되", "승인합", "we agreed", "we decided", "is approved", "đã thống nhất", "quyết định"]
        let followUp = ["공유하", "공유할", "공유해", "제출하", "제출할", "검토하", "검토할", "확인하", "확인할", "확인해", "전달하", "전달할", "전달해", "보내", "보낼", "준비하", "준비할", "작성하", "작성할", "수정하", "수정할", "수정해", "회신하", "회신할", "담당", "will send", "will review", "action item", "sẽ gửi", "sẽ kiểm tra"]
        for item in transcript {
            for quote in sentences(item.text) {
                let key = quote.lowercased().trimmingCharacters(in: .punctuationCharacters)
                    .split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
                guard key.count >= 3, !greetings.contains(key), seen.insert(key).inserted else { continue }
                let tentative = quote.contains("?") || quote.contains("？") ||
                    ["할까요", "인가요", "미확정", "미결정", "아직 결정", "아직 확정", "아직 승인", "not approved", "not decided", "chưa quyết định"].contains(where: key.contains)
                let isDecision = !tentative && decision.contains(where: key.contains)
                let isAction = !tentative && followUp.contains(where: key.contains)
                if isDecision { result.decisions.append(quote) }
                if isAction { result.actions.append(quote) }
                if !isDecision && !isAction && key.count >= 8 {
                    let score = subjects.filter(key.contains).count * 3 + min(2, key.count / 25)
                    general.append((general.count, score, quote))
                }
            }
        }
        // Pick three substantive sentences, then restore the order in which people said them.
        let selected = general.sorted { $0.score == $1.score ? $0.order < $1.order : $0.score > $1.score }.prefix(3)
        result.topics = selected.sorted { $0.order < $1.order }.map { $0.quote }
        return result
    }
}

enum MeetingFileError: LocalizedError {
    case invalidAudio, tooLong
    var errorDescription: String? {
        switch self {
        case .invalidAudio: return "녹음 파일의 형식을 읽을 수 없습니다."
        case .tooLong: return "한 녹음 파일의 최대 길이에 도달했습니다. 새 녹음을 시작하세요."
        }
    }
}

// A fixed PCM format lets a reopened meeting repair its WAV length even after a hard process exit.
enum MeetingWave {
    static let rate = 16_000
    static let bytesPerSecond = rate * 2
    static let headerBytes = 44

    private static func little<T: FixedWidthInteger>(_ number: T) -> Data {
        var value = number.littleEndian
        return withUnsafeBytes(of: &value) { Data($0) }
    }
    static func header(payload: Int) throws -> Data {
        guard payload >= 0, payload <= Int(UInt32.max) - 36 else { throw MeetingFileError.tooLong }
        var data = Data("RIFF".utf8)
        data.append(little(UInt32(36 + payload))); data.append(Data("WAVEfmt ".utf8))
        data.append(little(UInt32(16))); data.append(little(UInt16(1))); data.append(little(UInt16(1)))
        data.append(little(UInt32(rate))); data.append(little(UInt32(bytesPerSecond)))
        data.append(little(UInt16(2))); data.append(little(UInt16(16))); data.append(Data("data".utf8))
        data.append(little(UInt32(payload)))
        return data
    }
    static func repair(_ url: URL) throws -> Double {
        let file = try FileHandle(forUpdating: url)
        defer { try? file.close() }
        let length = Int(try file.seekToEnd())
        guard length >= headerBytes else { throw MeetingFileError.invalidAudio }
        try file.seek(toOffset: 0)
        let original = try file.read(upToCount: headerBytes)
        let bytes = (length - headerBytes) / 2 * 2
        let header = try header(payload: bytes)
        guard let original, original.count == headerBytes,
              original.prefix(4) == header.prefix(4), original[8..<40] == header[8..<40] else { throw MeetingFileError.invalidAudio }
        if length != bytes + headerBytes { try file.truncate(atOffset: UInt64(bytes + headerBytes)) }
        if original != header {
            try file.seek(toOffset: 0); try file.write(contentsOf: header); try file.synchronize()
        }
        return Double(bytes) / Double(bytesPerSecond)
    }
}

struct MeetingArchive {
    let folder: URL
    private var recordFile: URL { folder.appendingPathComponent("minutes.json") }
    private var draftFile: URL { folder.appendingPathComponent("notes.txt") }

    init(_ occurrence: MeetingOccurrence, root: URL? = nil) {
        let support = root ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        folder = support.appendingPathComponent("MeetingRecords", isDirectory: true).appendingPathComponent(occurrence.id, isDirectory: true)
    }
    func audioURL(_ clip: UUID) -> URL { folder.appendingPathComponent(clip.uuidString).appendingPathExtension("wav") }
    private func ensureFolder() throws {
        let fm = FileManager.default
        try fm.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        #if os(iOS)
        try fm.setAttributes([.protectionKey: FileProtectionType.complete], ofItemAtPath: folder.path)
        #endif
        var directory = folder, values = URLResourceValues()
        values.isExcludedFromBackup = true
        try directory.setResourceValues(values)
    }
    private func write(_ data: Data, to url: URL) throws {
        #if os(iOS)
        try data.write(to: url, options: [.atomic, .completeFileProtection])
        // Audio is appended and repaired through FileHandle on this same protected inode.
        try FileManager.default.setAttributes([.protectionKey: FileProtectionType.complete, .posixPermissions: 0o600],
                                              ofItemAtPath: url.path)
        #else
        try data.write(to: url, options: [.atomic])
        #endif
    }
    func read() throws -> MeetingRecord {
        let fm = FileManager.default
        var result = MeetingRecord()
        if fm.fileExists(atPath: recordFile.path) {
            result = try JSONDecoder().decode(MeetingRecord.self, from: Data(contentsOf: recordFile))
        }
        if fm.fileExists(atPath: draftFile.path) { result.draft = try String(contentsOf: draftFile, encoding: .utf8) }
        return result
    }
    func prepareShare(session: UUID, text: String) throws -> MeetingShare {
        if let old = try read().pendingShare { return old }
        let pending = MeetingShare(id: UUID(), session: session, text: text, firstAttempt: Date())
        try update { $0.pendingShare = pending }
        return pending
    }
    @discardableResult func finishShare(_ id: UUID) throws -> MeetingRecord {
        try update { if $0.pendingShare?.id == id { $0.pendingShare = nil } }
    }
    func saveDraft(_ text: String) throws {
        try ensureFolder()
        // Editing a line of notes never rewrites a long transcript in the middle of recording.
        try write(Data(text.utf8), to: draftFile)
    }
    @discardableResult func update(_ edit: (inout MeetingRecord) -> Void) throws -> MeetingRecord {
        try ensureFolder()
        var item = try read()
        edit(&item)
        try write(JSONEncoder().encode(item), to: recordFile)
        return item
    }
    func begin() throws -> MeetingClip {
        let clip = MeetingClip(id: UUID(), created: Date())
        try ensureFolder()
        try write(MeetingWave.header(payload: 0), to: audioURL(clip.id))
        do { try update { $0.clips.append(clip) } }
        catch { try? FileManager.default.removeItem(at: audioURL(clip.id)); throw error }
        return clip
    }
    @discardableResult func finish(_ id: UUID, interrupted: Bool) throws -> MeetingRecord {
        let duration = try MeetingWave.repair(audioURL(id))
        if duration == 0 { return try remove(id) }
        return try update { record in
            guard let i = record.clips.firstIndex(where: { $0.id == id }) else { return }
            record.clips[i].open = false
            record.clips[i].interrupted = interrupted
            record.clips[i].seconds = duration
        }
    }
    @discardableResult func remove(_ id: UUID) throws -> MeetingRecord {
        let u = audioURL(id)
        if FileManager.default.fileExists(atPath: u.path) { try FileManager.default.removeItem(at: u) }
        return try update { record in record.clips.removeAll { $0.id == id }; record.transcript.removeAll { $0.clip == id } }
    }
    func recover(excluding active: UUID? = nil) throws -> MeetingRecord {
        for clip in try read().clips where clip.id != active {
            if !FileManager.default.fileExists(atPath: audioURL(clip.id).path) { try remove(clip.id) }
            else if clip.open { try finish(clip.id, interrupted: true) }
        }
        return try read()
    }
}
