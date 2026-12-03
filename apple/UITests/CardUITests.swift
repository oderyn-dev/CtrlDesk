import XCTest

final class CardUITests: XCTestCase {
    func testUnpairedCardBookCanEditSearchAndDeleteTwoPeopleWithTheSameName() {
        let app = XCUIApplication()
        app.launch()
        XCTAssertTrue(app.buttons["Windows PC 연결"].waitForExistence(timeout:15),app.debugDescription)
        app.buttons["open-business-cards"].tap()
        let add = app.buttons["new-card"]
        XCTAssertTrue(add.waitForExistence(timeout:8))
        add.tap()
        XCTAssertFalse(app.buttons["save-card"].isEnabled)
        app.buttons["capture-card"].tap()
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format:"label CONTAINS %@", "카메라")).firstMatch.waitForExistence(timeout:6))
        app.buttons["cancel-card"].tap()
        XCTAssertEqual(app.buttons.matching(identifier:"saved-business-card").count,0)
        for company in ["Desk Alpha","Desk Beta"] {
            add.tap()
            let name = app.textFields["card-name"]
            name.tap(); name.typeText("Fixture contact")
            let employer = app.textFields["card-company"]
            employer.tap(); employer.typeText(company)
            app.buttons["save-card"].tap()
            XCTAssertTrue(add.waitForExistence(timeout:8))
        }
        let rows = app.buttons.matching(identifier:"saved-business-card")
        XCTAssertEqual(rows.count,2)
        let search = app.searchFields.firstMatch
        search.tap(); search.typeText("Alpha")
        XCTAssertEqual(rows.count,1)
        rows.firstMatch.tap()
        let mail = app.textFields["card-email"]
        mail.tap(); mail.typeText("design@example.test")
        app.buttons["save-card"].tap()
        app.terminate(); app.launch()
        app.buttons["open-business-cards"].tap()
        XCTAssertEqual(rows.count,2)
        search.tap(); search.typeText("design@example.test")
        XCTAssertEqual(rows.count,1)
        rows.firstMatch.tap()
        XCTAssertEqual(mail.value as? String,"design@example.test")
        removeCurrentCard(app)
        XCTAssertTrue(app.staticTexts["일치하는 명함이 없습니다."].waitForExistence(timeout:5))
        app.terminate(); app.launch()
        app.buttons["open-business-cards"].tap()
        XCTAssertEqual(rows.count,1)
        rows.firstMatch.tap()
        removeCurrentCard(app)
        XCTAssertTrue(app.staticTexts["아직 저장한 명함이 없습니다."].waitForExistence(timeout:8))
        app.buttons["close-cards"].tap()
    }
    func testSystemPhotoCanBeCancelledThenRecognizedAndSaved() {
        let app = XCUIApplication()
        app.launch()
        app.buttons["open-business-cards"].tap()
        app.buttons["new-card"].tap()
        app.buttons["pick-card-photo"].tap()
        let picker = app.descendants(matching:.any).matching(NSPredicate(format:"label IN %@",["Cancel","취소","Close","닫기"] as NSArray))
            .allElementsBoundByIndex.last(where:{ $0.isHittable && $0.identifier != "cancel-card" && $0.identifier != "close-cards" })
        guard let picker else { XCTFail("System Photos cancel control missing\n\(app.debugDescription)"); return }
        picker.tap()
        XCTAssertFalse(app.buttons["save-card"].isEnabled)
        app.buttons["pick-card-photo"].tap()
        let predicate = NSPredicate(format:"label BEGINSWITH[c] %@ OR label BEGINSWITH[c] %@ OR label BEGINSWITH[c] %@ OR label BEGINSWITH[c] %@", "Photo,", "Photo ", "사진,", "사진 ")
        var asset = app.descendants(matching:.any).matching(predicate).firstMatch
        if !asset.waitForExistence(timeout:8) {
            let grid = app.collectionViews.firstMatch
            asset = grid.cells.firstMatch
        }
        guard asset.waitForExistence(timeout:8) else {
            XCTFail("Synthetic card was not displayed by Photos\n\(app.debugDescription)"); return
        }
        asset.tap()
        let image = app.buttons["card-image"]
        XCTAssertTrue(image.waitForExistence(timeout:30),app.debugDescription)
        let email = app.textFields["card-email"]
        let matches = NSPredicate(format:"value CONTAINS[c] %@", "card@example.test")
        XCTAssertEqual(XCTWaiter.wait(for:[XCTNSPredicateExpectation(predicate:matches,object:email)],timeout:40),.completed,app.debugDescription)
        let contact = XCTAttachment(screenshot:XCUIScreen.main.screenshot())
        contact.name = "06-iPad-card-review"; contact.lifetime = .keepAlways; add(contact)
        app.buttons["save-card"].tap()
        let row = app.buttons.matching(identifier:"saved-business-card").firstMatch
        XCTAssertTrue(row.waitForExistence(timeout:10))
        row.tap()
        XCTAssertTrue(image.waitForExistence(timeout:8))
        XCTAssertEqual(email.value as? String,"card@example.test")
        removeCurrentCard(app)
        app.buttons["close-cards"].tap()
    }
    private func removeCurrentCard(_ app: XCUIApplication) {
        let remove = app.buttons["delete-card"]
        if !remove.isHittable { app.swipeUp() }
        remove.tap()
        app.buttons["confirm-card-delete"].tap()
    }
}
