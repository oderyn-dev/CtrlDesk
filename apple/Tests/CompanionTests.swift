import Foundation
import XCTest
@testable import CtrlDeskCore

final class CompanionTests: XCTestCase {
    private let pin = String(repeating:"a1",count:32)
    private let code = "A1B2C3D4E5F6G7H8_9"
    private func link(host: String = "192.168.1.2") -> String {
        "ctrldesk://pair?host=\(host)&port=7843&pin=\(pin)&code=\(code)"
    }
    func testPairingUsesOnlyTheUserConfirmedTLSEndpoint() throws {
        let parsed = try PairLink(link())
        XCTAssertEqual(parsed.code,code)
        XCTAssertEqual(try parsed.endpoint.url(path:"/v1/pair").absoluteString,"https://192.168.1.2:7843/v1/pair")
        XCTAssertThrowsError(try PairLink(link() + "&code=SecondAttempt23456"))
        XCTAssertThrowsError(try PairLink(link().replacingOccurrences(of:"7843",with:"65536")))
        XCTAssertThrowsError(try PairLink(link().replacingOccurrences(of:pin,with:"a123")))
        XCTAssertThrowsError(try PairLink(link(host:"bad%2Fhost")))
        XCTAssertThrowsError(try PairLink(link().replacingOccurrences(of:"//pair",with:"//user@pair")))
        XCTAssertThrowsError(try PairLink(link().replacingOccurrences(of:"ctrldesk:",with:"https:")))
        let ipv6 = try PairLink(link(host:"%3A%3A1"))
        XCTAssertEqual(try ipv6.endpoint.url(path:"/v1/agenda").absoluteString,"https://[::1]:7843/v1/agenda")
    }
    func testSixWeekGridAcrossYearBoundaryAndLeapDates() {
        let dates = Days.grid("2026-12-01")
        XCTAssertEqual(dates.count,42)
        XCTAssertEqual(dates.first,"2026-11-30")
        XCTAssertEqual(dates.last,"2027-01-10")
        XCTAssertEqual(Days.shifted("2026-12-31",months:1),"2027-01-01")
        XCTAssertNotNil(Days.date("2028-02-29"))
        XCTAssertNil(Days.date("2027-02-29"))
        XCTAssertFalse(Days.validTime("24:00"))
        XCTAssertTrue(Days.validTime("09:30"))
    }
    func testPCMultiDayFormattingAndVersion() throws {
        let bytes = Data(#"{"version":1,"from":"2026-11-30","to":"2027-01-10","events":[{"id":"one","title":"도면 검토","day":"2026-12-01","endDay":"2026-12-03","start":"09:30","end":"10:00","allDay":false,"kind":"meeting"}],"tasks":[{"id":"t1","title":"도면 회신","done":false,"due":"2026-12-03","stamp":"s1"}]}"#.utf8)
        let agenda = try JSONDecoder().decode(Agenda.self,from:bytes)
        try agenda.validate(from:"2026-11-30",to:"2027-01-10")
        XCTAssertThrowsError(try agenda.validate(from:"2026-12-01",to:"2027-01-10"))
        XCTAssertEqual(agenda.events(on:"2026-12-03").first?.clock,"09:30")
        XCTAssertTrue(agenda.events(on:"2026-12-04").isEmpty)
        XCTAssertEqual(agenda.tasks.first?.stamp,"s1")
        let updated = Data(String(decoding:bytes,as:UTF8.self).replacingOccurrences(of:"\"version\":1",with:"\"version\":2").utf8)
        XCTAssertThrowsError(try JSONDecoder().decode(Agenda.self,from:updated).validate(from:"2026-11-30",to:"2027-01-10"))
    }
    func testQueuePersistsSameOperationIDAndPreventsDoubleToggle() throws {
        var cache = DeskCache(session:UUID())
        let add = Pending(entry:EntryDraft(day:"2026-12-03",title:"시운전 회의",start:"09:30",kind:"event"))
        let toggle = Pending(task:TaskChange(id:"local-task",title:"도면",stamp:"before",done:true))
        try cache.append(add)
        try cache.append(toggle)
        XCTAssertThrowsError(try cache.append(toggle))
        let restored = try JSONDecoder().decode(DeskCache.self,from:JSONEncoder().encode(cache))
        XCTAssertEqual(restored.pending.first?.entry?.id,add.entry?.id)
        XCTAssertNotNil(UUID(uuidString:add.entry!.id))
    }
    func testInFlightWidgetCannotRestoreOldDeviceData() throws {
        let location = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        defer { try? FileManager.default.removeItem(at:location) }
        let disk = CacheDisk(directory:location), old=UUID(), current=UUID()
        try disk.replace(session:old)
        try disk.modify(session:old) { state in try state.append(Pending(entry:EntryDraft(day:"2026-12-01",title:"더미",start:"",kind:"event"))) }
        try disk.replace(session:current)
        XCTAssertThrowsError(try disk.modify(session:old) { _ in })
        try disk.clearIfCurrent(old)
        XCTAssertEqual(try disk.read().session,current)
        XCTAssertTrue(try disk.read().pending.isEmpty)
        try disk.clearIfCurrent(current)
        XCTAssertNil(try disk.read().session)
    }
    func testOrderingSnapshotsDoesNotReintroduceStaleAgenda() {
        let date = Date(timeIntervalSince1970:200)
        let agenda = Agenda(version:1,from:"2026-11-30",to:"2027-01-10",events:[],tasks:[])
        var cache = DeskCache(session:UUID())
        cache.save(Page(started:date,agenda:agenda),month:"2026-12",acknowledged:[])
        cache.save(Page(started:date.addingTimeInterval(-10),agenda:agenda),month:"2026-12",acknowledged:[])
        XCTAssertEqual(cache.pageDate(for:"2026-12-05"),date)
    }
    func testHandoffMatchesPCContract() throws {
        let text = #"{"id":"1f4b4217-37bc-4c84-aba0-8b9d32843c89","text":"ECO-가상: 회의 결정사항","createdUtc":"2026-12-03T11:00:00Z"}"#
        let item = try JSONDecoder().decode(DeskHandoff.self,from:Data(text.utf8))
        XCTAssertNotNil(UUID(uuidString:item.id))
        XCTAssertTrue(item.text.contains("회의"))
        XCTAssertTrue(DeskHandoff.validText("가상 회의\n안건\t1"))
        XCTAssertFalse(DeskHandoff.validText(String(repeating:"😀",count:2001)))
        XCTAssertFalse(DeskHandoff.validText("A\u{0000}B"))
        XCTAssertFalse(Days.validTitle("회의\n제목"))
    }
    func testCachedMonthsReuseTheLatestGlobalTaskStatus() {
        let first = DeskTask(id:"fixture",title:"회신",done:false,due:nil,stamp:"s1")
        let done = DeskTask(id:"fixture",title:"회신",done:true,due:nil,stamp:"s2")
        let early = Agenda(version:1,from:"2026-11-30",to:"2027-01-10",events:[],tasks:[first])
        let later = Agenda(version:1,from:"2026-12-28",to:"2027-02-07",events:[],tasks:[done])
        let date = Date()
        var cache = DeskCache(session:UUID())
        cache.save(Page(started:date,agenda:early),month:"2026-12",acknowledged:[])
        cache.save(Page(started:date.addingTimeInterval(5),agenda:later),month:"2027-01",acknowledged:[])
        XCTAssertEqual(cache.agenda(for:"2026-12-05")?.tasks.first?.done,true)
    }

    func testPCZoneIsDecodedAndNamedOnlyWhenTheClockDiffers() throws {
        let json = #"{"version":1,"from":"2026-11-30","to":"2027-01-10","zone":"Asia/Seoul","events":[],"tasks":[]}"#
        XCTAssertEqual(try JSONDecoder().decode(Agenda.self, from: Data(json.utf8)).zone, "Asia/Seoul")
        let older = #"{"version":1,"from":"2026-11-30","to":"2027-01-10","events":[],"tasks":[]}"#
        XCTAssertNil(try JSONDecoder().decode(Agenda.self, from: Data(older.utf8)).zone)
        let now = Date(timeIntervalSince1970: 1_796_346_000), bacNinh = TimeZone(identifier: "Asia/Ho_Chi_Minh")!
        XCTAssertEqual(Agenda.zoneNotice("Asia/Seoul", local: bacNinh, at: now), "이 기기 시간대로 바꿔 표시 (PC UTC+09:00)")
        XCTAssertNil(Agenda.zoneNotice("Asia/Bangkok", local: bacNinh, at: now))
        XCTAssertNil(Agenda.zoneNotice(nil, local: bacNinh, at: now))
        XCTAssertNil(Agenda.zoneNotice("Not/AZone", local: bacNinh, at: now))
    }

    func testSeoulTimesAreShownOnTheBacNinhClock() throws {
        let json = #"{"version":1,"from":"2026-11-30","to":"2027-01-10","zone":"Asia/Seoul","events":[{"id":"a","title":"아침 회의","day":"2026-12-04","start":"01:30","end":"02:30","allDay":false},{"id":"b","title":"야간 점검","day":"2026-12-04","start":"23:00","end":"00:00","allDay":false},{"id":"c","title":"휴무","day":"2026-12-04","allDay":true}],"tasks":[]}"#
        let agenda = try JSONDecoder().decode(Agenda.self, from: Data(json.utf8))
        let bacNinh = TimeZone(identifier: "Asia/Ho_Chi_Minh")!
        let early = agenda.events(on: "2026-12-03", local: bacNinh)
        XCTAssertEqual(early.map(\.id), ["a"])
        XCTAssertEqual(early.first?.start, "23:30")
        XCTAssertEqual(early.first?.end, "00:30")
        XCTAssertEqual(early.first?.endDay, "2026-12-04")
        let night = agenda.events(on: "2026-12-04", local: bacNinh).first { $0.id == "b" }
        XCTAssertEqual(night?.start, "21:00")
        XCTAssertEqual(night?.end, "22:00")
        XCTAssertNil(night?.endDay)
        XCTAssertEqual(agenda.events(on: "2026-12-04", local: bacNinh).first?.id, "c")
        XCTAssertEqual(agenda.events(on: "2026-12-04", local: TimeZone(identifier: "Asia/Seoul")!).first { $0.id == "a" }?.start, "01:30")
        XCTAssertEqual(try JSONDecoder().decode(EntryDraft.self, from: Data(#"{"id":"x","day":"2026-12-04","title":"t","start":"","kind":"task"}"#.utf8)).zone, nil)
    }
}
