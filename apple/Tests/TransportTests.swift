import Foundation
import XCTest
@testable import CtrlDeskCore

#if os(macOS)
final class TransportTests: XCTestCase {
    private func readyData(for peer: Process, in folder: URL) async throws -> Data {
        let file = folder.appendingPathComponent("ready.json")
        let clock = ContinuousClock()
        let deadline = clock.now.advanced(by:.seconds(45))
        while clock.now < deadline {
            if FileManager.default.fileExists(atPath:file.path) { return try Data(contentsOf:file) }
            guard peer.isRunning else {
                throw NSError(domain:"CtrlDeskFixture", code:1, userInfo:[
                    NSLocalizedDescriptionKey:"Synthetic TLS server exited with status \(peer.terminationStatus) before publishing its numeric addresses."
                ])
            }
            try await Task.sleep(for:.milliseconds(100))
        }
        throw NSError(domain:"CtrlDeskFixture", code:2, userInfo:[
            NSLocalizedDescriptionKey:"Synthetic TLS server did not publish its numeric addresses within 45 seconds."
        ])
    }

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
        let data = try await readyData(for:peer, in:folder)
        let pc = try JSONDecoder().decode(Ready.self, from:data)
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
    func testMovingPCChecksOnlyAuthenticatedProbeBeforeReplayingWork() async throws {
        struct Ready: Decodable {
            let pin, oldHost, newHost, foreignPin: String
            let oldPort, foreignPort: Int
            let ports: [String:Int]
        }
        guard ProcessInfo.processInfo.environment["CTRLDESK_TEST_NEW_HOST"] != nil else {
            throw XCTSkip("Configure the private test addresses for this TLS integration scenario.")
        }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:folder) }
        let fixture = URL(fileURLWithPath:#filePath).deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("TestSupport/mock_pc.py")
        let peer = Process()
        peer.executableURL = URL(fileURLWithPath:"/usr/bin/env")
        peer.arguments = ["python3",fixture.path,folder.path]
        try peer.run()
        defer { if peer.isRunning { peer.terminate(); peer.waitUntilExit() } }
        let data = try await readyData(for:peer, in:folder)
        let pc = try JSONDecoder().decode(Ready.self, from:data)
        let account = try await DeviceAPI.pair(PairLink("ctrldesk://pair?host=\(pc.oldHost)&port=\(pc.oldPort)&pin=\(pc.pin)&code=a-test-grant-123456"),name:"출장 iPad")
        func verify(_ port: Int, _ pin: String) async throws -> Credential {
            try await DeviceAPI.verifiedAddress(ReconnectLink("ctrldesk://reconnect?host=\(pc.newHost)&port=\(port)&pin=\(pin)"), current:account)
        }
        do { _ = try await verify(pc.foreignPort,pc.foreignPin); XCTFail("foreign link passed") } catch DeskError.otherPC {}
        do { _ = try await verify(pc.foreignPort,pc.pin); XCTFail("foreign TLS received bearer") } catch DeskError.certificate {}
        do { _ = try await verify(pc.ports["revoked"]!,pc.pin); XCTFail("revoked candidate accepted") } catch DeskError.revoked {}
        for role in ["bad-version","bad-status"] {
            do { _ = try await verify(pc.ports[role]!,pc.pin); XCTFail(role) } catch DeskError.format {}
        }
        let moved = try await verify(pc.ports["after"]!,pc.pin)
        XCTAssertEqual(moved.session,account.session)
        XCTAssertEqual(moved.token,account.token)
        let note = UUID().uuidString.lowercased()
        do { try await DeviceAPI(account).send(text:"출장 회의 메모",id:note); XCTFail("expected ambiguous reply") }
        catch DeskError.unavailable {}
        try await DeviceAPI(moved).send(text:"출장 회의 메모",id:note)
        struct Inbox: Decodable { let items: [DeskHandoff] }
        let bytes = try await DeviceAPI(moved).request("GET","/fixture/to-pc")
        XCTAssertEqual(try JSONDecoder().decode(Inbox.self,from:bytes).items.map(\.id),[note])
        let trace = try String(contentsOf:folder.appendingPathComponent("route-trace.jsonl"),encoding:.utf8)
        struct Call: Decodable { let peer,method,path:String }
        let calls = try trace.split(separator:"\n").map { try JSONDecoder().decode(Call.self,from:Data($0.utf8)) }
        XCTAssertEqual(calls.filter { $0.path == "/v1/pair" }.map(\.peer),["before"])
        XCTAssertFalse(calls.contains { $0.peer == "foreign" })
        XCTAssertEqual(calls.filter { $0.peer == "revoked" }.map(\.path),["/v1/device"])
        XCTAssertEqual(calls.first { $0.peer == "after" }?.path,"/v1/device")
    }

}
#endif
