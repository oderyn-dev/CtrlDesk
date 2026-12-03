import XCTest

final class MeetingUITests: XCTestCase {
    private func reveal(_ element: XCUIElement, in app: XCUIApplication, upwards: Bool) {
        for _ in 0..<6 {
            if element.exists && element.isHittable { return }
            if upwards { app.swipeUp() } else { app.swipeDown() }
        }
        XCTAssertTrue(element.exists && element.isHittable, app.debugDescription)
    }
    private func capture(_ name: String) {
        let item = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        item.name = name; item.lifetime = .keepAlways; add(item)
    }
    private func replacePreview(in app: XCUIApplication, with replacement: String) {
        let editor = app.textViews["meeting-excerpt"]
        app.buttons["clear-meeting-excerpt"].tap()
        XCTAssertEqual((editor.value as? String) ?? "", "")
        XCTAssertFalse(app.buttons["send-meeting-share"].isEnabled)
        editor.tap(); editor.typeText(replacement)
        XCTAssertEqual(editor.value as? String, replacement)
        XCTAssertTrue(app.buttons["send-meeting-share"].isEnabled)
    }
    func testOpenCalendarMeetingWriteReopenAndReadTheSameNote() throws {
        continueAfterFailure = false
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
        replacePreview(in: app, with: "Review QA note - cancelled")
        app.buttons["cancel-meeting-share"].tap()
        XCTAssertEqual(note.value as? String, "Review QA note")
        let screenshot = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        screenshot.name = "07-iPad-meeting-note"; screenshot.lifetime = .keepAlways; add(screenshot)
        app.terminate(); app.launch()
        XCTAssertTrue(row.waitForExistence(timeout: 14), app.debugDescription)
        row.tap()
        XCTAssertTrue(note.waitForExistence(timeout: 8))
        XCTAssertTrue((note.value as? String ?? "").contains("Review QA note"))
        let decision = app.buttons["결정 후보 문장을 PC로 보내기"].firstMatch
        reveal(app.buttons["후속 작업 후보 문장을 PC로 보내기"].firstMatch, in: app, upwards: true)
        for label in ["주요 논의", "현장 설계 기준이 변경되었습니다.", "결정 후보", "도면을 승인했습니다.", "후속 작업 후보", "내일까지 검토 결과를 보내겠습니다."] {
            XCTAssertTrue(app.staticTexts[label].exists, label)
        }
        capture("08-iPad-meeting-summary")
        decision.tap()
        XCTAssertTrue(chosen.waitForExistence(timeout: 8))
        XCTAssertEqual(chosen.value as? String, "도면을 승인했습니다.")
        replacePreview(in: app, with: "Review QA note - shared")
        capture("09-iPad-selected-text")
        app.buttons["send-meeting-share"].tap()
        let sent = app.staticTexts["선택한 글을 PC로 보냈습니다."]
        if !sent.waitForExistence(timeout: 6) { reveal(sent, in: app, upwards: false) }
        reveal(decision, in: app, upwards: true)
        XCTAssertTrue(app.staticTexts["도면을 승인했습니다."].exists)
        reveal(note, in: app, upwards: false)
        XCTAssertEqual(note.value as? String, "Review QA note")
        app.buttons["close-meeting"].tap()
        app.buttons["pc-connection"].tap()
        XCTAssertEqual(general.value as? String, "Retained pending QA")
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format: "label BEGINSWITH %@", "전송 결과 확인 대기")).firstMatch.exists)
        app.buttons["disconnect"].tap(); app.buttons["confirm-disconnect"].tap()
        app.terminate()
    }
}
