#if os(macOS)
import Foundation
import XCTest
@testable import CtrlDeskCore
@testable import CtrlDeskCards

final class BusinessCardTests: XCTestCase {
    private func fixture(in directory: URL, blank: Bool = false) throws -> Data {
        let output = directory.appendingPathComponent(blank ? "blank.png" : "card.png")
        let script = URL(fileURLWithPath:#filePath).deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("TestSupport/make-card.swift")
        let process = Process()
        process.executableURL = URL(fileURLWithPath:"/usr/bin/xcrun")
        process.arguments = ["swift",script.path,output.path] + (blank ? ["--blank"] : [])
        try process.run(); process.waitUntilExit()
        XCTAssertEqual(process.terminationStatus,0)
        return try Data(contentsOf:output)
    }
    func testRealVisionOnSyntheticKoreanCardAndManualPhotoFallback() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        try FileManager.default.createDirectory(at:root,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:root) }
        let normalized = try CardRecognition.image(fixture(in:root))
        let lines = try CardRecognition.lines(in:normalized)
        let parsed = CardRecognition.parse(lines)
        XCTAssertTrue(lines.joined().contains("가상"),lines.joined(separator:" | "))
        XCTAssertEqual(parsed.email.lowercased(),"card@example.test",lines.joined(separator:" | "))
        XCTAssertEqual(parsed.phone.filter(\.isNumber),"12025550144",lines.joined(separator:" | "))
        let book = BusinessCardBook(directory:root.appendingPathComponent("BusinessCards"))
        let blank = try CardRecognition.image(fixture(in:root,blank:true))
        XCTAssertTrue(try CardRecognition.lines(in:blank).isEmpty)
        let photoOnly = try await book.save(BusinessCard(),photo:.replace(blank))
        let saved = try await book.image(for:photoOnly)
        XCTAssertEqual(saved,blank)
        let before = try await book.all()
        XCTAssertEqual(before.map(\.title),["명함 사진"])
        var corrected = photoOnly; corrected.name = "직접 입력"
        let updated = try await book.save(corrected)
        XCTAssertEqual(updated.photoID,photoOnly.photoID)
        XCTAssertThrowsError(try CardRecognition.image(Data([97,98])))
    }
    func testConfirmedEditsArePrivateIndependentAndSupportDuplicateNames() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        defer { try? FileManager.default.removeItem(at:root) }
        let directory = root.appendingPathComponent("BusinessCards",isDirectory:true)
        let book = BusinessCardBook(directory:directory)
        let cache = CacheDisk(directory:root.appendingPathComponent("PairedCalendar",isDirectory:true))
        let original = UUID()
        try cache.replace(session:original)
        var card = BusinessCard()
        card.name = "이예시"; card.company = "가상설계"; card.phone = "010-0000-0000"
        let one = try await book.save(card)
        var two = BusinessCard(); two.name = card.name; two.company = "테스트사"
        let other = try await book.save(two)
        XCTAssertNotEqual(one.id,other.id)
        do { _ = try await book.save(BusinessCard()); XCTFail("Empty record without a photo") } catch CardError.empty {}
        try cache.clearIfCurrent(original)
        try cache.replace(session:UUID())
        let reopened = BusinessCardBook(directory:directory)
        let list = try await reopened.all()
        XCTAssertEqual(list.count,2)
        XCTAssertEqual(list.filter { $0.matches("0100000") }.map(\.id),[one.id])
        XCTAssertEqual(list.filter { $0.matches("테스트사") }.map(\.id),[other.id])
        XCTAssertEqual(try directory.resourceValues(forKeys:[.isExcludedFromBackupKey]).isExcludedFromBackup,true)
        var changed = one; changed.role = "전장 설계"
        _ = try await reopened.save(changed)
        try await reopened.remove(other.id)
        let remaining = try await reopened.all()
        XCTAssertEqual(remaining.map(\.role),["전장 설계"])
        var filled = BusinessCard(); filled.name = "사용자 수정"
        filled.fillEmptyFields(from:CardRecognition.parse(["이름: 가상담당", "회사: 예시회사", "직무", "Mail: user@example.test"]))
        XCTAssertEqual(filled.name,"사용자 수정")
        XCTAssertEqual(filled.company,"예시회사")
    }
}
#endif
