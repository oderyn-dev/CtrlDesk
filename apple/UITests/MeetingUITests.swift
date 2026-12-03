import XCTest

final class MeetingUITests: XCTestCase {
    func testOpenCalendarMeetingWriteReopenAndReadTheSameNote() throws {
        let app = XCUIApplication()
        app.launch()
        let row = app.buttons["open-meeting-record"].firstMatch
        if app.buttons["오늘"].exists { app.buttons["오늘"].tap() }
        if !row.waitForExistence(timeout: 2) {
            let pc = app.buttons["pc-connection"]
            if pc.isHittable { pc.tap() }
            let field = app.secureTextFields["pairing-link"]
            XCTAssertTrue(field.waitForExistence(timeout: 8), app.debugDescription)
            let resource = try XCTUnwrap(Bundle(for: Self.self).url(forResource: "pc-link", withExtension: "txt"))
            let url = try String(contentsOf: resource, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines)
            field.tap(); field.typeText(url); app.buttons["confirm-pc"].tap()
            XCTAssertTrue(app.textViews["outgoing-text"].waitForExistence(timeout: 20))
            app.buttons["connection-close"].tap()
        }
        XCTAssertTrue(row.waitForExistence(timeout: 18), app.debugDescription)
        app.buttons["pc-connection"].tap()
        let general = app.textViews["outgoing-text"]
        XCTAssertTrue(general.waitForExistence(timeout: 8))
        general.tap(); general.typeText("Retained pending QA")
        app.buttons["send-text"].tap()
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format: "label BEGINSWITH %@", "전송 결과 확인 대기")).firstMatch.waitForExistence(timeout: 12))
        app.buttons["connection-close"].tap()
        row.tap()
        XCTAssertTrue(app.buttons["meeting-start"].waitForExistence(timeout: 10))
        let note = app.textViews["meeting-draft"]
        note.tap(); note.typeText("Review QA note")
        if app.buttons["필기 완료"].isHittable { app.buttons["필기 완료"].tap() }
        app.buttons["meeting-share-draft"].tap()
        let chosen = app.textViews["meeting-excerpt"]
        XCTAssertTrue(chosen.waitForExistence(timeout: 8))
        chosen.tap(); chosen.typeKey("a", modifierFlags: .command); chosen.typeText("Review QA note - cancelled")
        app.buttons["cancel-meeting-share"].tap()
        XCTAssertEqual(note.value as? String, "Review QA note")
        let screenshot = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        screenshot.name = "07-iPad-meeting-note"; screenshot.lifetime = .keepAlways; add(screenshot)
        app.terminate(); app.launch()
        XCTAssertTrue(row.waitForExistence(timeout: 14), app.debugDescription)
        row.tap()
        XCTAssertTrue(note.waitForExistence(timeout: 8))
        XCTAssertTrue((note.value as? String ?? "").contains("Review QA note"))
        app.buttons["meeting-share-draft"].tap()
        XCTAssertTrue(chosen.waitForExistence(timeout: 8))
        chosen.tap(); chosen.typeKey("a", modifierFlags: .command); chosen.typeText("Review QA note - shared")
        app.buttons["send-meeting-share"].tap()
        XCTAssertTrue(app.staticTexts["선택한 글을 PC로 보냈습니다."].waitForExistence(timeout: 16), app.debugDescription)
        XCTAssertEqual(note.value as? String, "Review QA note")
        app.buttons["close-meeting"].tap()
        app.buttons["pc-connection"].tap()
        XCTAssertEqual(general.value as? String, "Retained pending QA")
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format: "label BEGINSWITH %@", "전송 결과 확인 대기")).firstMatch.exists)
        app.buttons["disconnect"].tap(); app.buttons["confirm-disconnect"].tap()
        app.terminate()
    }
}
