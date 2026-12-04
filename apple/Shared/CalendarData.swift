import Foundation

enum DeskError: LocalizedError {
    case addressLink, otherPC, staleEndpoint, retryExpired
    case link, revoked, expired, conflict, unavailable, format, storage, queueFull, certificate, unpaired, inboxFull, invalidInput
    var errorDescription: String? {
        switch self {
        case .link: return "Windows에서 새 연결 링크를 복사해 주세요."
        case .addressLink: return "Windows 기기 연결에서 발급한 PC 주소 변경 링크를 붙여넣으세요."
        case .otherPC: return "등록된 PC와 인증서 지문이 다릅니다. 같은 PC의 주소 변경 QR을 확인하세요."
        case .staleEndpoint: return "PC 연결 정보가 바뀌었습니다."
        case .retryExpired: return "이 메모의 수신 여부를 PC에서 확인한 뒤 새 메모로 작성하세요."
        case .revoked: return "Windows에서 이 기기의 권한이 해제됐습니다. Windows에서 다시 연결하세요."
        case .expired: return "연결 코드가 만료됐습니다. Windows에서 새 링크를 만드세요."
        case .conflict: return "PC에서 항목이 바뀌었습니다. 최신 내용과 보류 중인 변경을 확인하세요."
        case .unavailable: return "PC에 연결할 수 없습니다. 같은 Wi-Fi와 기기의 로컬 네트워크 권한을 확인하세요."
        case .format: return "PC에서 받은 달력 형식을 읽을 수 없습니다."
        case .storage: return "기기에 달력을 저장할 수 없습니다."
        case .queueFull: return "전송 대기 항목이 가득 찼습니다. PC에 연결해 동기화해 주세요."
        case .certificate: return "연결한 PC의 인증서가 달라졌습니다. Windows에서 새 연결 링크를 확인하세요."
        case .unpaired: return "먼저 Windows PC에 연결하세요."
        case .inboxFull: return "PC의 전송함이나 등록 한도에 도달했습니다. Windows 기기 연결 설정에서 확인하세요."
        case .invalidInput: return "입력한 글자와 길이를 확인하세요."
        }
    }
}

struct Endpoint: Codable, Equatable {
    let host: String
    let port: Int
    let pin: String

    func url(path: String, query: [URLQueryItem] = []) throws -> URL {
        var c = URLComponents()
        c.scheme = "https"
        c.host = host.contains(":") && !host.hasPrefix("[") ? "[\(host)]" : host
        c.port = port
        c.path = path
        c.queryItems = query.isEmpty ? nil : query
        guard let url = c.url else { throw DeskError.link }
        return url
    }
}

struct PairLink: Equatable {
    let endpoint: Endpoint
    let code: String
    init(_ text: String) throws {
        let raw = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard raw.utf8.count <= 2048, let c = URLComponents(string: raw),
              c.scheme?.lowercased() == "ctrldesk", c.host == "pair", c.path.isEmpty,
              c.user == nil, c.password == nil, c.fragment == nil, c.port == nil else { throw DeskError.link }
        let items = c.queryItems ?? []
        func field(_ name: String) throws -> String {
            let values = items.filter { $0.name == name }
            guard values.count == 1, let value = values[0].value, !value.isEmpty else { throw DeskError.link }
            return value
        }
        let host = try field("host")
        let port = try field("port")
        let pin = try field("pin").lowercased()
        let code = try field("code")
        guard host.utf8.count <= 253, host.range(of: #"^[A-Za-z0-9.:\[\]-]+$"#, options: .regularExpression) != nil,
              let number = Int(port), (1...65535).contains(number),
              pin.range(of: #"^[0-9a-f]{64}$"#, options: .regularExpression) != nil,
              code.range(of: #"^[A-Za-z0-9_-]{16,256}$"#, options: .regularExpression) != nil else { throw DeskError.link }
        self.endpoint = Endpoint(host: host, port: number, pin: pin)
        self.code = code
        _ = try endpoint.url(path: "/v1/pair")
    }
}

struct Credential: Codable, Equatable {
    let session: UUID
    let endpoint: Endpoint
    let token: String
}

enum Days {
    static var calendar: Calendar {
        var c = Calendar(identifier: .gregorian)
        c.locale = Locale(identifier: "ko_KR")
        c.timeZone = TimeZone(secondsFromGMT: 0)!
        c.firstWeekday = 2
        return c
    }
    static let weekdays = ["월", "화", "수", "목", "금", "토", "일"]
    static func key(_ date: Date) -> String {
        let p = calendar.dateComponents([.year,.month,.day], from: date)
        return String(format: "%04d-%02d-%02d",p.year!,p.month!,p.day!)
    }
    static func date(_ key: String) -> Date? {
        guard key.utf8.count == 10 else { return nil }
        let p = key.split(separator: "-").compactMap { Int($0) }
        guard p.count == 3, (1900...9998).contains(p[0]),
              let date = calendar.date(from: DateComponents(year: p[0],month: p[1],day: p[2])), self.key(date) == key else { return nil }
        return date
    }
    static func today(_ now: Date = Date()) -> String {
        var local = calendar
        local.timeZone = .current
        let p = local.dateComponents([.year,.month,.day], from: now)
        return String(format: "%04d-%02d-%02d",p.year!,p.month!,p.day!)
    }
    static func month(_ day: String) -> String { String(day.prefix(7)) }
    static func monthStart(_ day: String) -> Date { date(month(day) + "-01") ?? date(today())! }
    static func shifted(_ day: String, months: Int) -> String {
        key(calendar.date(byAdding: .month, value: months, to: monthStart(day))!)
    }
    static func grid(_ day: String) -> [String] {
        let first = monthStart(day)
        let lead = (calendar.component(.weekday, from: first) + 5) % 7
        return (0..<42).map { key(calendar.date(byAdding: .day, value: $0-lead, to: first)!) }
    }
    static func monthTitle(_ day: String) -> String {
        let p = calendar.dateComponents([.year,.month], from: monthStart(day))
        return "\(p.year!)년 \(p.month!)월"
    }
    static func shortLabel(_ day: String) -> String {
        guard let d = date(day) else { return day }
        let c = calendar.dateComponents([.month,.day,.weekday], from: d)
        return "\(c.month!)월 \(c.day!)일 (\(weekdays[(c.weekday!+5)%7]))"
    }
    static func validTime(_ text: String) -> Bool {
        text.range(of: #"^(?:[01][0-9]|2[0-3]):[0-5][0-9]$"#,options:.regularExpression) != nil
    }
    static func validTitle(_ title: String) -> Bool {
        !title.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty && title.utf16.count <= 200 &&
            !title.unicodeScalars.contains(where:CharacterSet.controlCharacters.contains)
    }
}

struct DeskEvent: Codable, Identifiable, Equatable {
    let id, title, day: String
    let endDay, start, end: String?
    let allDay: Bool
    let kind: String?
    func occurs(_ date: String) -> Bool {
        let last = (endDay?.isEmpty == false ? endDay : nil) ?? day
        return day <= date && date <= last
    }
    var clock: String { allDay ? "종일" : (start ?? "") }

    /// The same event on this device's clock. The PC sends wall-clock times in its own zone, so a phone
    /// in another zone would otherwise show a Seoul 09:30 meeting as 09:30 local time.
    func shifted(from pc: TimeZone, to local: TimeZone) -> DeskEvent {
        guard !allDay, let first = start, Days.validTime(first), pc.identifier != local.identifier,
              let begin = DeskEvent.instant(day, first, pc) else { return self }
        let last = (endDay?.isEmpty == false ? endDay : nil) ?? day
        let (newDay, newStart) = DeskEvent.wall(begin, local)
        var newLast = newDay, newEnd = end
        if let finishText = end, Days.validTime(finishText), var finish = DeskEvent.instant(last, finishText, pc) {
            // endDay is the last day the event covers, so an end at 00:00 belongs to the following midnight.
            if finish <= begin { finish = finish.addingTimeInterval(86_400) }
            let (endDate, endClock) = DeskEvent.wall(finish, local)
            newEnd = endClock
            newLast = endClock == "00:00" ? Days.key(Days.date(endDate)!.addingTimeInterval(-43_200)) : endDate
            if newLast < newDay { newLast = newDay }
        } else if last != day, let shiftedLast = Days.date(last) {
            let offset = Days.date(newDay)!.timeIntervalSince(Days.date(day)!)
            newLast = Days.key(shiftedLast.addingTimeInterval(offset))
        }
        return DeskEvent(id: id, title: title, day: newDay, endDay: newLast == newDay ? nil : newLast,
                         start: newStart, end: newEnd, allDay: false, kind: kind)
    }

    private static func instant(_ day: String, _ clock: String, _ zone: TimeZone) -> Date? {
        let parts = (day + "-" + clock.replacingOccurrences(of: ":", with: "-")).split(separator: "-").compactMap { Int($0) }
        guard parts.count == 5 else { return nil }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        return calendar.date(from: DateComponents(year: parts[0], month: parts[1], day: parts[2], hour: parts[3], minute: parts[4]))
    }

    private static func wall(_ date: Date, _ zone: TimeZone) -> (String, String) {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        let c = calendar.dateComponents([.year, .month, .day, .hour, .minute], from: date)
        return (String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!), String(format: "%02d:%02d", c.hour!, c.minute!))
    }
}

struct DeskTask: Codable, Identifiable, Equatable {
    let id, title: String
    var done: Bool
    let due: String?
    let stamp: String
}
struct Agenda: Codable, Equatable {
    let version: Int
    let from, to: String
    var events: [DeskEvent]
    var tasks: [DeskTask]
    /// IANA zone of the PC's wall clock for event times; absent from PCs before 1.8.21.
    var zone: String? = nil
    /// A notice when the PC's clock is offset from this device's; event times are then shown converted to this device.
    static func zoneNotice(_ pcZone: String?, local: TimeZone = .current, at now: Date = Date()) -> String? {
        guard let name = pcZone, !name.isEmpty, let pc = TimeZone(identifier: name) else { return nil }
        let seconds = pc.secondsFromGMT(for: now)
        guard seconds != local.secondsFromGMT(for: now) else { return nil }
        let sign = seconds < 0 ? "-" : "+", minutes = abs(seconds) / 60
        return "이 기기 시간대로 바꿔 표시 (PC UTC" + sign + String(format: "%02d:%02d", minutes / 60, minutes % 60) + ")"
    }
    func validate(from first: String, to last: String) throws {
        guard version == 1, from == first, to == last,
              events.allSatisfy({ !$0.id.isEmpty && Days.date($0.day) != nil }),
              tasks.allSatisfy({ !$0.id.isEmpty && !$0.stamp.isEmpty }) else { throw DeskError.format }
    }
    func events(on day: String, local: TimeZone = .current) -> [DeskEvent] {
        let pc = zone.flatMap { $0.isEmpty ? nil : TimeZone(identifier: $0) }
        let shown = pc.map { pc in events.map { $0.shifted(from: pc, to: local) } } ?? events
        return shown.filter { $0.occurs(day) }.sorted {
            if $0.allDay != $1.allDay { return $0.allDay }
            if $0.start != $1.start { return ($0.start ?? "") < ($1.start ?? "") }
            return ($0.title,$0.id) < ($1.title,$1.id)
        }
    }
}
struct EntryDraft: Codable, Equatable {
    var id = UUID().uuidString.lowercased()
    var day, title, start, kind: String
    /// IANA zone `day`/`start` were typed in, so the PC stores the same instant. Optional so drafts queued
    /// by older builds still decode; those are sent without a zone and kept as the PC's wall clock.
    var zone: String? = TimeZone.current.identifier
}
struct TaskChange: Codable, Equatable {
    let id, title, stamp: String
    let done: Bool
}
struct Pending: Codable, Identifiable, Equatable {
    let id: UUID
    let entry: EntryDraft?
    let task: TaskChange?
    var conflict = false
    init(entry: EntryDraft) { self.id = UUID(); self.entry = entry; self.task = nil }
    init(task: TaskChange) { self.id = UUID(); self.task = task; self.entry = nil }
    var title: String { entry?.title ?? task?.title ?? "" }
}
struct Page: Codable {
    let started: Date
    let agenda: Agenda
}
struct DeskCache: Codable {
    var session: UUID?
    var pages: [String:Page] = [:]
    var pending: [Pending] = []
    var paired: Bool { session != nil }
    func agenda(for day: String) -> Agenda? {
        guard var value = pages[Days.month(day)]?.agenda else { return nil }
        // Tasks are global on the PC. Use the newest task snapshot even when browsing an older cached month.
        if let latest = pages.values.max(by:{ $0.started < $1.started }) { value.tasks = latest.agenda.tasks }
        return value
    }
    func pageDate(for day: String) -> Date? { pages[Days.month(day)]?.started }
    mutating func save(_ page: Page, month: String, acknowledged: Set<UUID>) {
        if pages[month].map({ $0.started <= page.started }) ?? true { pages[month] = page }
        for key in pages.sorted(by: {$0.value.started > $1.value.started}).dropFirst(8).map(\.key) {
            pages.removeValue(forKey: key)
        }
        pending.removeAll { acknowledged.contains($0.id) }
    }
    mutating func append(_ operation: Pending) throws {
        guard session != nil else { throw DeskError.unpaired }
        guard pending.count < 200 else { throw DeskError.queueFull }
        if let task = operation.task, pending.contains(where: {$0.task?.id == task.id}) { throw DeskError.conflict }
        pending.append(operation)
    }
}
