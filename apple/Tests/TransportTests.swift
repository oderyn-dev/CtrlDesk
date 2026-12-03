import Foundation
import XCTest
@testable import CtrlDeskCore

#if os(macOS)
final class TransportTests: XCTestCase {
    func testPinnedLocalPCWorkflow() async throws {
        struct Ready: Decodable { let port: Int; let pin: String }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:folder) }
        let fixture = URL(fileURLWithPath:#filePath).deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("TestSupport/mock_pc.py")
        let peer = Process()
        peer.executableURL = URL(fileURLWithPath:"/usr/bin/env")
        peer.arguments = ["python3",fixture.path,folder.path]
        try peer.run()
        defer { if peer.isRunning { peer.terminate(); peer.waitUntilExit() } }
        let readyURL = folder.appendingPathComponent("ready.json")
        for _ in 0..<100 where !FileManager.default.fileExists(atPath:readyURL.path) && peer.isRunning {
            try await Task.sleep(nanoseconds:100_000_000)
        }
        let pc = try JSONDecoder().decode(Ready.self,from:Data(contentsOf:readyURL))
        func grant(_ pin: String) throws -> PairLink {
            try PairLink("ctrldesk://pair?host=127.0.0.1&port=\(pc.port)&pin=\(pin)&code=a-test-grant-123456")
        }
        do {
            _ = try await DeviceAPI.pair(grant(String(repeating:"0",count:64)),name:"test")
            XCTFail("unexpected success for a replaced certificate")
        } catch DeskError.certificate {}
        let account = try await DeviceAPI.pair(grant(pc.pin),name:"가상 iPad")
        let api = DeviceAPI(account), day = "2026-12-03"
        let added = Pending(entry:EntryDraft(day:day,title:"가상 회의",start:"09:30",kind:"event"))
        try await api.apply(added)
        try await api.apply(added)
        let initial = try await api.agenda(for:day)
        XCTAssertEqual(initial.events(on:day).map(\.title),["가상 회의"])
        let original = try XCTUnwrap(initial.tasks.first)
        try await api.apply(Pending(task:TaskChange(id:original.id,title:original.title,stamp:original.stamp,done:true)))
        do {
            try await api.apply(Pending(task:TaskChange(id:original.id,title:original.title,stamp:original.stamp,done:false)))
            XCTFail("expected conflict for a stale task")
        } catch DeskError.conflict {}
        let noteID = UUID().uuidString.lowercased()
        try await api.send(text:"선택한 회의 메모",id:noteID)
        try await api.send(text:"선택한 회의 메모",id:noteID)
        struct PCInbox: Decodable { let items: [DeskHandoff] }
        let received = try await api.request("GET","/fixture/to-pc")
        XCTAssertEqual(try JSONDecoder().decode(PCInbox.self,from:received).items.map(\.id),[noteID])
        let notes = try await api.handoffs()
        XCTAssertEqual(notes.map(\.text),["가상 PC 회의 메모"])
        XCTAssertFalse(notes.contains { $0.id == noteID })
        try await api.dismiss(try XCTUnwrap(notes.first))
        let empty = try await api.handoffs()
        XCTAssertTrue(empty.isEmpty)
        do {
            _ = try await api.request("GET","/fixture/redirect")
            XCTFail("client followed an HTTP redirect")
        } catch is DeskError {}
        let revoked = DeviceAPI(Credential(session:UUID(),endpoint:account.endpoint,token:"revoked-fixture"))
        do {
            _ = try await revoked.agenda(for:day)
            XCTFail("expected revoked credential")
        } catch DeskError.revoked {}
    }
}
#endif
