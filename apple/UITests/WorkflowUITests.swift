import XCTest

final class WorkflowUITests: XCTestCase {
    func testOpenCalendarAndReviewPairingOnIPad() {
        let app = XCUIApplication()
        app.launch()
        XCTAssertTrue(app.buttons["previous-month"].waitForExistence(timeout:15))
        app.buttons["previous-month"].tap()
        save("01-iPad-calendar")
        let account = app.buttons["pc-connection"]
        XCTAssertTrue(account.exists)
        account.tap()
        let link = app.secureTextFields["pairing-link"]
        XCTAssertTrue(link.waitForExistence(timeout:5))
        let confirm = app.buttons["confirm-pc"]
        XCTAssertFalse(confirm.isEnabled)
        link.tap()
        link.typeText("wrong-link")
        XCTAssertFalse(confirm.isEnabled)
        save("02-iPad-pairing")
    }
    func testPairReadAndSendChosenTextOnIPad() throws {
        let resource = try XCTUnwrap(Bundle(for:Self.self).url(forResource:"pc-link",withExtension:"txt"))
        let value = try String(contentsOf:resource,encoding:.utf8).trimmingCharacters(in:.whitespacesAndNewlines)
        guard value.hasPrefix("ctrldesk://pair?") else { throw XCTSkip("Start the local synthetic PC fixture for the pairing UI scenario.") }
        let app = XCUIApplication()
        app.open(try XCTUnwrap(URL(string:value)))
        let confirm = app.buttons["confirm-pc"]
        XCTAssertTrue(confirm.waitForExistence(timeout:10))
        XCTAssertTrue(confirm.isEnabled)
        confirm.tap()
        let out = app.textViews["outgoing-text"]
        XCTAssertTrue(out.waitForExistence(timeout:25),app.debugDescription)
        XCTAssertTrue(app.staticTexts["가상 PC 회의 메모"].waitForExistence(timeout:15))
        out.tap()
        out.typeText("CtrlDesk iPad fixture memo")
        app.buttons["send-text"].tap()
        XCTAssertTrue(app.staticTexts["PC로 보냈습니다."].waitForExistence(timeout:15))
        app.buttons["connection-close"].tap()
        app.open(try XCTUnwrap(URL(string:"ctrldesk://day?date=2026-12-03")))
        XCTAssertTrue(app.staticTexts["가상 설계 검토"].firstMatch.waitForExistence(timeout:15))
        save("03-iPad-paired-calendar")
        app.buttons["pc-connection"].tap()
        app.buttons["disconnect"].tap()
        app.buttons["confirm-disconnect"].tap()
        XCTAssertTrue(app.secureTextFields["pairing-link"].waitForExistence(timeout:8))
    }
    private func save(_ name: String) {
        let capture = XCTAttachment(screenshot:XCUIScreen.main.screenshot())
        capture.name = name
        capture.lifetime = .keepAlways
        add(capture)
    }
}
