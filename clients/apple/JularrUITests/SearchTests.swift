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
        field.typeText("var")
        XCTAssertTrue(app.staticTexts["Varnholm"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
        XCTAssertEqual(field.value as? String, "var")
        picture("getippt-\(name)")
        field.typeText("\n")
        XCTAssertTrue(app.staticTexts["In deiner Bibliothek"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
        picture("gefunden-\(name)")
    }

    func testTypingUpright() { search(landscape: false, "hoch") }

    func testTypingAcross() { search(landscape: true, "quer") }

    /// What is there and what is missing side by side, as rows while typing and as covers after Return.
    func testMissingTitles() {
        XCUIDevice.shared.orientation = isPad ? .landscapeLeft : .portrait
        let arguments = app.launchArguments
        for appearance in ["dark", "light"] {
            app.launchArguments = arguments.map { $0 == "dark" ? appearance : $0 } + ["-demo", "start"]
            app.launch()
            let field = openSearch()
            field.tap()
            field.typeText("der")
            let name = "Spider-Man: Brand New Day"
            XCTAssertTrue(app.staticTexts[name].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
            picture("fehlende-getippt-\(appearance)")
            field.typeText("\n")
            let missing = app.buttons["title-spiderman"].firstMatch
            XCTAssertTrue(app.staticTexts["In deiner Bibliothek"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
            for _ in 0..<4 where !(missing.exists && missing.isHittable) { app.swipeUp() }
            XCTAssertTrue(missing.exists, app.debugDescription)
            // The covers come from the net.
            Thread.sleep(forTimeInterval: 4)
            picture("fehlende-gefunden-\(appearance)")
        }
    }

    /// Windows as narrow as beside another app, where the system rearranges the bar too.
    func testTypingInNarrowWindows() throws {
        try XCTSkipUnless(isPad, "only an iPad has narrow windows")
        let arguments = app.launchArguments
        for (width, name) in [(375, "schmal"), (590, "halb")] {
            app.launchArguments = arguments
            search(landscape: true, width: width, name)
        }
    }

    /// The whole way against a server of the test: connect, pair, then search; the question has to arrive there. Then
    /// once more as every day: the app was closed and knows its account. This time the catalogs outside are slower than
    /// the app's patience, and the library's hits must not wait for them.
    func testSearchReachesTheServer() throws {
        let server = try FakeServer()
        XCTAssertGreaterThan(server.port, 0)
        XCUIDevice.shared.orientation = .portrait
        app.launch()
        let address = app.textFields["server-address"]
        XCTAssertTrue(address.waitForExistence(timeout: 60), app.debugDescription)
        address.tap()
        address.typeText("http://127.0.0.1:\(server.port)\n")
        typeAndFind(on: server, timeout: 20)

        app.terminate()
        server.delayOnline(by: 20)
        app.launch()
        typeAndFind(on: server, timeout: 10)
        XCTAssertTrue(app.descendants(matching: .any)["search-online"].firstMatch.exists, app.debugDescription)
        picture("online-sucht")
        XCTAssertTrue(app.descendants(matching: .any)["search-only-own"].firstMatch.waitForExistence(timeout: 40), app.debugDescription)
        XCTAssertTrue(app.staticTexts["Varnholm"].firstMatch.exists)
        picture("online-schweigt")
    }

    /// This server suggests nothing, so the search follows by itself. Return at once would skip the suggestions.
    private func typeAndFind(on server: FakeServer, timeout: TimeInterval) {
        let field = openSearch()
        let before = server.requests.count
        field.tap()
        field.typeText("var")
        XCTAssertTrue(app.staticTexts["Varnholm"].firstMatch.waitForExistence(timeout: timeout), "\(server.requests)")
        for path in ["/discover/suggestions", "/discover/search"] {
            XCTAssertTrue(server.requests.dropFirst(before).contains { $0.contains(path) && $0.contains("var") }, "\(server.requests)")
        }
    }
}
