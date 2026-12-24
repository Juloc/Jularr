import UIKit
import XCTest

/// The search by hand: into the page as a person goes there, tap the field, type, press Return.
@MainActor
final class SearchTests: XCTestCase {
    private var app: XCUIApplication!
    private var isPad: Bool { UIDevice.current.userInterfaceIdiom == .pad }

    override func setUp() async throws {
        continueAfterFailure = false
    }

    private func start(landscape: Bool) {
        XCUIDevice.shared.orientation = landscape ? .landscapeLeft : .portrait
        app = XCUIApplication()
        app.launchArguments = ["-demo", "start", "-appearance", "dark", "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
        app.launch()
        XCTAssertTrue(app.staticTexts["pending"].firstMatch.waitForExistence(timeout: 60), "app did not start")
    }

    private func picture(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "\(isPad ? "ipad" : "iphone")-tippen-\(name)"
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    private func typeAndSearch(_ name: String) {
        // The way in: the sidebar's row, the tab bar's button.
        let entry = app.descendants(matching: .any).matching(NSPredicate(format: "label IN {'Suchen', 'Suche', 'Search'} AND elementType IN {9, 75, 48, 58}"))
        picture("\(name)-1-vorher")
        XCTAssertTrue(entry.firstMatch.waitForExistence(timeout: 20), app.debugDescription)
        print("ENTRIES \(entry.allElementsBoundByIndex.map(\.debugDescription))")
        entry.firstMatch.tap()

        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 20), app.debugDescription)
        picture("\(name)-2-seite")
        field.tap()
        Thread.sleep(forTimeInterval: 2)
        picture("\(name)-3-feld")
        print("KEYBOARD \(app.keyboards.count) FIELD \(field.debugDescription)")
        field.typeText("sil")
        Thread.sleep(forTimeInterval: 3)
        picture("\(name)-4-getippt")
        XCTAssertEqual(field.value as? String, "sil")
        XCTAssertTrue(app.staticTexts["Silo"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
        field.typeText("\n")
        Thread.sleep(forTimeInterval: 3)
        picture("\(name)-5-enter")
        XCTAssertTrue(app.staticTexts["In deiner Bibliothek"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
    }

    func testTypingUpright() {
        start(landscape: false)
        typeAndSearch("hoch")
    }

    func testTypingAcross() {
        start(landscape: true)
        typeAndSearch("quer")
    }
}
