import Foundation
import XCTest
@testable import CtrlDeskCore

final class ReconnectionTests: XCTestCase {
    let pin = String(repeating:"a9",count:32)
    func uri(_ host: String = "192.168.1.40", _ port: String = "4319", _ fingerprint: String? = nil) -> String {
        "ctrldesk://reconnect?host=\(host)&port=\(port)&pin=\(fingerprint ?? pin)"
    }
    func testLocalAddressAndEnrollmentRemainSeparate() throws {
        let endpoint = try ReconnectLink(uri("172.31.255.254")).endpoint
        XCTAssertEqual(endpoint.host,"172.31.255.254")
        for host in ["172.32.1.1","127.0.0.1","192.168.0.01","192.168.1.256","pc.local","10.1.1","::1","8.8.8.8","10.1.1.2%2Fexample"] {
            XCTAssertThrowsError(try ReconnectLink(uri(host)),host)
        }
        for value in [uri()+"&code=join-a-new-account", uri()+"&pin="+pin,uri()+"#path",uri("10.0.0.1","65536"),
                      uri("10.0.0.1","006"), uri().replacingOccurrences(of:"//reconnect",with:"//user@reconnect")] {
            XCTAssertThrowsError(try ReconnectLink(value))
        }
        XCTAssertThrowsError(try PairLink(uri()))
        let old = Credential(session:UUID(),endpoint:Endpoint(host:"10.0.0.8",port:77,pin:pin),token:"private-fixture")
        let moved = try ReconnectLink(uri()).candidate(for:old)
        XCTAssertEqual(moved.session,old.session)
        XCTAssertEqual(moved.token,old.token)
        XCTAssertThrowsError(try ReconnectLink(uri("10.0.0.7","31",String(repeating:"00",count:32))).candidate(for:old))
    }
    func testLateMoveAndOldRevocationCannotAffectNewEndpointOrNewRegistration() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        defer { try? FileManager.default.removeItem(at:folder) }
        let disk = CacheDisk(directory:folder)
        let original = Credential(session:UUID(),endpoint:Endpoint(host:"10.1.0.2",port:42,pin:pin),token:"test-one")
        let moved = try ReconnectLink(uri()).candidate(for:original)
        var secure: Credential? = original
        try disk.replace(session:original.session)
        let op = Pending(entry:EntryDraft(day:"2026-12-03",title:"현장 회의",start:"09:30",kind:"event"))
        try disk.modify(session:original.session) { try $0.append(op) }
        var draft = HandoffDraft(session:original.session,text:"작성 중 회의 메모")
        try disk.saveDraft(draft)
        try disk.move(original,to:moved,readCredential:{secure},writeCredential:{secure=$0})
        XCTAssertEqual(try disk.read().pending,[op])
        XCTAssertEqual(try disk.readDraft(session:original.session),draft)
        XCTAssertFalse(try disk.retire(original,readCredential:{secure},removeCredential:{secure=nil}))
        XCTAssertEqual(secure,moved)
        XCTAssertThrowsError(try disk.move(original,to:moved,readCredential:{secure},writeCredential:{secure=$0}))
        XCTAssertTrue(try disk.retire(moved,readCredential:{secure},removeCredential:{secure=nil}))
        XCTAssertNil(try disk.read().session)
        XCTAssertNil(try disk.readDraft(session:original.session))
        let next = Credential(session:UUID(),endpoint:moved.endpoint,token:"test-two")
        secure = next
        try disk.replace(session:next.session)
        XCTAssertThrowsError(try disk.move(original,to:moved,readCredential:{secure},writeCredential:{secure=$0}))
        XCTAssertThrowsError(try disk.saveDraft(draft))
        XCTAssertNil(try disk.readDraft(session:next.session))
        let at = Date()
        XCTAssertFalse(draft.canRetryAfterMove(at:at))
        draft.firstAttempt = at
        XCTAssertTrue(draft.canRetryAfterMove(at:at.addingTimeInterval(3)))
        XCTAssertFalse(draft.canRetryAfterMove(at:at.addingTimeInterval(24*3600)))
        draft.retriedAfterMove = true
        XCTAssertFalse(draft.canRetryAfterMove(at:at.addingTimeInterval(5)))
    }
}
