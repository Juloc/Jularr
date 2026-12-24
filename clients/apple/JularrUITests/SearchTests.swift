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

    /// The whole way against a server of its own: connect, pair, then search; the question has to arrive there.
    func testSearchReachesTheServer() throws {
        let server = try FakeServer()
        XCTAssertGreaterThan(server.port, 0)
        XCUIDevice.shared.orientation = isPad ? .landscapeLeft : .portrait
        app = XCUIApplication()
        app.launchArguments = ["-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
        app.launch()

        let address = app.textFields["server-address"]
        XCTAssertTrue(address.waitForExistence(timeout: 60), app.debugDescription)
        address.tap()
        address.typeText("http://127.0.0.1:\(server.port)\n")
        let entry = app.descendants(matching: .any).matching(NSPredicate(format: "label IN {'Suchen', 'Suche', 'Search'} AND elementType IN {9, 75, 48, 58}")).firstMatch
        if !entry.waitForExistence(timeout: 40) {
            picture("server-kein-start")
            XCTFail("\(server.requests)\n\(app.debugDescription)")
        }
        picture("server-1-start")
        entry.tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 20), app.debugDescription)
        field.tap()
        Thread.sleep(forTimeInterval: 2)
        picture("server-2-feld")
        field.typeText("sil")
        Thread.sleep(forTimeInterval: 4)
        picture("server-3-getippt")
        print("ASKED \(server.requests)")
        XCTAssertTrue(server.requests.contains { $0.contains("/discover/suggestions") && $0.contains("sil") }, "\(server.requests)")
        field.typeText("\n")
        Thread.sleep(forTimeInterval: 4)
        picture("server-4-enter")
        print("ASKED \(server.requests)")
        XCTAssertTrue(server.requests.contains { $0.contains("/discover/search") && $0.contains("sil") }, "\(server.requests)")
        XCTAssertTrue(app.staticTexts["Silo"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
    }
}
