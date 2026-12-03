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
    private func fixtureLink() throws -> URL {
        let resource = try XCTUnwrap(Bundle(for:Self.self).url(forResource:"pc-link",withExtension:"txt"))
        let value = try String(contentsOf:resource,encoding:.utf8).trimmingCharacters(in:.whitespacesAndNewlines)
        guard value.hasPrefix("ctrldesk://pair?") else { throw XCTSkip("Start the local synthetic PC fixture for the pairing UI scenario.") }
        return try XCTUnwrap(URL(string:value))
    }
    func testColdSystemURLReviewsThePCBeforePairing() throws {
        let app = XCUIApplication()
        // The test runner can start before installing its target app. Exercise an installed, stopped app.
        app.launch()
        XCTAssertTrue(app.buttons["pc-connection"].waitForExistence(timeout:12))
        app.terminate()
        XCTAssertTrue(app.wait(for:.notRunning,timeout:8))
        XCUIDevice.shared.system.open(try fixtureLink())
        let system = XCUIApplication(bundleIdentifier:"com.apple.springboard")
        let prompt = system.alerts.firstMatch
        if prompt.waitForExistence(timeout:2) {
            let open = prompt.buttons.matching(NSPredicate(format:"label IN %@",["Open","열기"] as NSArray)).firstMatch
            if open.exists { open.tap() }
        }
        let confirm = app.buttons["confirm-pc"]
        guard confirm.waitForExistence(timeout:15) else {
            save("cold-url-failure")
            XCTFail("Registration sheet missing. App \(app.debugDescription)\nSystem \(system.alerts.debugDescription)")
            return
        }
        XCTAssertTrue(confirm.isEnabled)
        save("04-iPad-system-link")
    }
    func testPairReadAndSendChosenTextOnIPad() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["pc-connection"].tap()
        let field = app.secureTextFields["pairing-link"]
        XCTAssertTrue(field.waitForExistence(timeout:8))
        field.tap()
        field.typeText(try fixtureLink().absoluteString)
        let confirm = app.buttons["confirm-pc"]
        XCTAssertTrue(confirm.isEnabled)
        confirm.tap()
        let out = app.textViews["outgoing-text"]
        guard out.waitForExistence(timeout:25) else {
            save("link-entry-failure")
            XCTFail("Registration failed. \(app.debugDescription)")
            return
        }
        XCTAssertTrue(app.staticTexts["가상 PC 회의 메모"].waitForExistence(timeout:15))
        // Start a new process to read the saved token from Keychain and the calendar from the app group.
        app.terminate()
        app.launch()
        XCTAssertTrue(app.staticTexts["가상 설계 검토"].firstMatch.waitForExistence(timeout:15),app.debugDescription)
        save("03-iPad-paired-calendar")
        app.buttons["pc-connection"].tap()
        XCTAssertTrue(out.waitForExistence(timeout:8))
        out.tap()
        out.typeText("CtrlDesk iPad fixture memo")
        app.buttons["send-text"].tap()
        XCTAssertTrue(app.staticTexts["PC로 보냈습니다."].waitForExistence(timeout:15))
        app.buttons["disconnect"].tap()
        app.buttons["confirm-disconnect"].tap()
        XCTAssertTrue(app.secureTextFields["pairing-link"].waitForExistence(timeout:8))
    }
    func testMovePCAddressPreservesUnsentWorkAndWidgetDate() throws {
        struct Fixture: Decodable { let before, after, slow, revoked, foreign, newHost: String }
        let resource = try XCTUnwrap(Bundle(for:Self.self).url(forResource:"address-fixture",withExtension:"txt"))
        let pcs = try JSONDecoder().decode(Fixture.self,from:Data(contentsOf:resource))
        let app = XCUIApplication()
        app.launch()
        app.buttons["pc-connection"].tap()
        let pair = app.secureTextFields["pairing-link"]
        XCTAssertTrue(pair.waitForExistence(timeout:12))
        pair.tap(); pair.typeText(pcs.before)
        app.buttons["confirm-pc"].tap()
        let draft = app.textViews["outgoing-text"]
        XCTAssertTrue(draft.waitForExistence(timeout:20),app.debugDescription)
        app.buttons["connection-close"].tap()
        app.buttons["add-entry"].tap()
        let title = app.textFields["entry-title"]
        title.tap(); title.typeText("Moved fixture review")
        app.buttons["save-entry"].tap()
        XCTAssertTrue(app.staticTexts["PC 전송 대기 1"].waitForExistence(timeout:12))
        app.buttons["pc-connection"].tap()
        draft.tap(); draft.typeText("CtrlDesk travel handoff")
        app.buttons["send-text"].tap()
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format:"label BEGINSWITH %@", "전송 결과 확인 대기")).firstMatch.waitForExistence(timeout:15))
        app.terminate(); app.launch()
        XCTAssertTrue(app.staticTexts["PC 전송 대기 1"].waitForExistence(timeout:12))
        app.buttons["pc-connection"].tap()
        XCTAssertEqual(draft.value as? String,"CtrlDesk travel handoff")
        let review = app.buttons["confirm-address"]
        let cancel = app.buttons["cancel-address"]
        func enter(_ value: String) {
            app.buttons["change-pc-address"].tap()
            let field = app.textFields["address-link"]
            XCTAssertTrue(field.waitForExistence(timeout:8))
            field.tap(); field.typeText(value)
        }
        enter(pcs.foreign)
        XCTAssertFalse(review.isEnabled)
        cancel.tap()
        enter(pcs.slow)
        review.tap()
        cancel.tap()
        enter(pcs.revoked)
        review.tap()
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format:"label BEGINSWITH %@", "새 주소에서 기존 등록")).firstMatch.waitForExistence(timeout:15))
        cancel.tap()
        XCTAssertEqual(draft.value as? String,"CtrlDesk travel handoff")
        app.buttons["connection-close"].tap()
        openSystemURL(try XCTUnwrap(URL(string:pcs.after)))
        XCTAssertTrue(review.waitForExistence(timeout:12),app.debugDescription)
        XCTAssertTrue(review.isEnabled)
        XCTAssertTrue(app.staticTexts["저장된 메모 1건 · 일정·할 일 전송 대기 1건"].exists)
        save("05-iPad-address-change")
        review.tap()
        let current = app.descendants(matching:.any).matching(identifier:"current-pc-address").firstMatch
        XCTAssertTrue(current.waitForExistence(timeout:15))
        XCTAssertTrue(app.staticTexts["PC로 보냈습니다."].waitForExistence(timeout:20),app.debugDescription)
        XCTAssertTrue(current.label.contains(pcs.newHost),current.label)
        app.buttons["connection-close"].tap()
        XCTAssertTrue(app.staticTexts["Moved fixture review"].firstMatch.waitForExistence(timeout:15))
        XCTAssertFalse(app.staticTexts["PC 전송 대기 1"].exists)
        app.terminate(); app.launch()
        app.buttons["pc-connection"].tap()
        XCTAssertTrue(current.label.contains(pcs.newHost),current.label)
        XCTAssertTrue((draft.value as? String ?? "").isEmpty)
        // This is the same URL a tapped date in the large WidgetKit calendar passes to the app.
        openSystemURL(try XCTUnwrap(URL(string:"ctrldesk://day?date=2030-02-14")))
        XCTAssertTrue(app.staticTexts["2030년 2월"].waitForExistence(timeout:12),app.debugDescription)
        XCTAssertTrue(app.staticTexts["2월 14일 (목)"].exists)
        app.buttons["pc-connection"].tap()
        app.buttons["disconnect"].tap()
        app.buttons["confirm-disconnect"].tap()
        XCTAssertTrue(pair.waitForExistence(timeout:8))
        app.terminate()
    }
    private func openSystemURL(_ url: URL) {
        XCUIDevice.shared.system.open(url)
        let system = XCUIApplication(bundleIdentifier:"com.apple.springboard")
        let prompt = system.alerts.firstMatch
        if prompt.waitForExistence(timeout:2) {
            let open = prompt.buttons.matching(NSPredicate(format:"label IN %@",["Open","열기"] as NSArray)).firstMatch
            if open.exists { open.tap() }
        }
    }
    private func save(_ name: String) {
        let capture = XCTAttachment(screenshot:XCUIScreen.main.screenshot())
        capture.name = name
        capture.lifetime = .keepAlways
        add(capture)
    }
}
