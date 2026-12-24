import UIKit
import XCTest

/// The search by hand: into the page as a person goes there, tap the field, type, press Return.
@MainActor
final class SearchTests: XCTestCase {
    private var app: XCUIApplication!
    private var isPad: Bool { UIDevice.current.userInterfaceIdiom == .pad }

    override func setUp() async throws {
        continueAfterFailure = false
        app = XCUIApplication()
        app.launchArguments = ["-appearance", "dark", "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
    }

    private func picture(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "\(isPad ? "ipad" : "iphone")-suche-\(name)"
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    /// The sidebar's row on the iPad, the tab bar's button on the phone; then the field, ready to type.
    private func openSearch() -> XCUIElement {
        // 9 is a button, 75 a cell.
        let entry = app.descendants(matching: .any)
            .matching(NSPredicate(format: "label == 'Suchen' AND elementType IN {9, 75}")).firstMatch
        XCTAssertTrue(entry.waitForExistence(timeout: 60), app.debugDescription)
        entry.tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 20), "no field to type in: \(app.debugDescription)")
        return field
    }

    private func search(landscape: Bool, width: Int? = nil, _ name: String) {
        XCUIDevice.shared.orientation = landscape ? .landscapeLeft : .portrait
        app.launchArguments += ["-demo", "start"]
        if let width { app.launchArguments += ["-demo-width", "\(width)"] }
        app.launch()
        let field = openSearch()
        picture("feld-\(name)")
        field.tap()
        field.typeText("sil")
        XCTAssertTrue(app.staticTexts["Silo"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
        XCTAssertEqual(field.value as? String, "sil")
        picture("getippt-\(name)")
        field.typeText("\n")
        XCTAssertTrue(app.staticTexts["In deiner Bibliothek"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
        picture("gefunden-\(name)")
    }

    func testTypingUpright() { search(landscape: false, "hoch") }

    func testTypingAcross() { search(landscape: true, "quer") }

    /// Windows as narrow as beside another app, where the system rearranges the bar too.
    func testTypingInNarrowWindows() throws {
        try XCTSkipUnless(isPad, "only an iPad has narrow windows")
        let arguments = app.launchArguments
        for (width, name) in [(375, "schmal"), (590, "halb")] {
            app.launchArguments = arguments
            search(landscape: true, width: width, name)
        }
    }

    /// The whole way against a server of the test: connect, pair, then search; the question has to arrive there.
    func testSearchReachesTheServer() throws {
        let server = try FakeServer()
        XCTAssertGreaterThan(server.port, 0)
        XCUIDevice.shared.orientation = .portrait
        app.launch()
        let address = app.textFields["server-address"]
        XCTAssertTrue(address.waitForExistence(timeout: 60), app.debugDescription)
        address.tap()
        address.typeText("http://127.0.0.1:\(server.port)\n")

        let field = openSearch()
        field.tap()
        field.typeText("sil")
        // This server suggests nothing, so the search follows by itself. Return at once would skip the suggestions.
        XCTAssertTrue(app.staticTexts["Silo"].firstMatch.waitForExistence(timeout: 20), "\(server.requests)")
        for path in ["/discover/suggestions", "/discover/search"] {
            XCTAssertTrue(server.requests.contains { $0.contains(path) && $0.contains("sil") }, "\(server.requests)")
        }
    }
}
