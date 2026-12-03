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
    private func save(_ name: String) {
        let capture = XCTAttachment(screenshot:XCUIScreen.main.screenshot())
        capture.name = name
        capture.lifetime = .keepAlways
        add(capture)
    }
}
