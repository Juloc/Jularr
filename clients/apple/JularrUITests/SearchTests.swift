import UIKit
import XCTest

/// The owner's way on an iPad held sideways: watch something, library, favourites, then search with the keys on screen.
@MainActor
final class SearchTests: XCTestCase {
    private var app: XCUIApplication!
    private var isPad: Bool { UIDevice.current.userInterfaceIdiom == .pad }

    override func setUp() async throws {
        continueAfterFailure = false
        XCUIDevice.shared.orientation = isPad ? .landscapeLeft : .portrait
        app = XCUIApplication()
        app.launchArguments = ["-appearance", "dark", "-AppleLanguages", "(de)", "-AppleLocale", "de_DE",
                               "-AppleKeyboards", "(\"de_DE@sw=QWERTZ-German;hw=Automatic\")"]
    }

    private func picture(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "\(isPad ? "ipad" : "iphone")-weg-\(name)"
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    private func go(_ label: String) {
        let labels = label == "Suchen" ? ["Suchen", "Suche", "Search"] : [label]
        let entry = app.descendants(matching: .any)
            .matching(NSPredicate(format: "label IN %@ AND elementType IN {9, 75}", labels as NSArray)).firstMatch
        XCTAssertTrue(entry.waitForExistence(timeout: 60), "\(label)\n\(app.debugDescription)")
        entry.tap()
        Thread.sleep(forTimeInterval: 1.5)
    }

    /// Every letter by its key on the screen's keyboard.
    private func press(_ text: String) {
        let keyboard = app.keyboards.firstMatch
        XCTAssertTrue(keyboard.waitForExistence(timeout: 10), "no keyboard\n\(app.debugDescription)")
        for letter in text {
            let small = keyboard.keys[String(letter)]
            let key = small.exists ? small : keyboard.keys[String(letter).uppercased()]
            XCTAssertTrue(key.waitForExistence(timeout: 5), "\(letter)\n\(app.debugDescription)")
            key.tap()
            Thread.sleep(forTimeInterval: 0.15)
        }
    }

    private func search(_ name: String, server: FakeServer?) {
        go("Suchen")
        picture("\(name)-1-seite")
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 20), app.debugDescription)
        field.tap()
        Thread.sleep(forTimeInterval: 2)
        picture("\(name)-2-tastatur")
        press("silo")
        Thread.sleep(forTimeInterval: 4)
        picture("\(name)-3-getippt")
        print("FIELD \(name) \(String(describing: field.value)) ASKED \(server?.requests.filter { $0.lowercased().contains("sil") } ?? [])")
        XCTAssertTrue(app.staticTexts["Silo"].firstMatch.waitForExistence(timeout: 10), "\(server?.requests ?? [])\n\(app.debugDescription)")
        app.keyboards.buttons.matching(NSPredicate(format: "label IN {'Suchen', 'suchen', 'Search', 'search'}")).firstMatch.tap()
        Thread.sleep(forTimeInterval: 3)
        picture("\(name)-4-gesucht")
        XCTAssertTrue(app.staticTexts["Silo"].firstMatch.waitForExistence(timeout: 10), app.debugDescription)
    }

    func testDemoWay() {
        app.launchArguments += ["-demo", "start"]
        app.launch()
        XCTAssertTrue(app.staticTexts["pending"].firstMatch.waitForExistence(timeout: 60))
        go("Bibliothek")
        // The words open the page, the cover plays.
        let words = app.descendants(matching: .any).matching(NSPredicate(format: "identifier BEGINSWITH 'title-'")).firstMatch
        XCTAssertTrue(words.waitForExistence(timeout: 20), app.debugDescription)
        words.tap()
        Thread.sleep(forTimeInterval: 2)
        app.navigationBars.buttons.firstMatch.tap()
        Thread.sleep(forTimeInterval: 1)
        play()
        go("Favoriten")
        search("demo", server: nil)
    }

    private func play() {
        let cover = app.descendants(matching: .any).matching(NSPredicate(format: "identifier BEGINSWITH 'cover-'")).firstMatch
        XCTAssertTrue(cover.waitForExistence(timeout: 20), app.debugDescription)
        cover.tap()
        Thread.sleep(forTimeInterval: 6)
        picture("player")
        let close = app.buttons.matching(NSPredicate(format: "label IN {'Schließen', 'Close'}")).firstMatch
        if !close.isHittable { app.windows.firstMatch.tap() }
        XCTAssertTrue(close.waitForExistence(timeout: 10), app.debugDescription)
        close.tap()
        Thread.sleep(forTimeInterval: 2)
    }

    /// The same with a server that writes down what it is asked.
    func testServerWay() throws {
        let server = try FakeServer()
        app.launch()
        let address = app.textFields["server-address"]
        XCTAssertTrue(address.waitForExistence(timeout: 60), app.debugDescription)
        address.tap()
        address.typeText("http://127.0.0.1:\(server.port)\n")
        go("Bibliothek")
        play()
        go("Favoriten")
        search("server", server: server)
        print("ASKED \(server.requests)")
        XCTAssertTrue(server.requests.contains { $0.contains("/discover/suggestions") && $0.lowercased().contains("sil") }, "\(server.requests)")
        XCTAssertTrue(server.requests.contains { $0.contains("/discover/search") && $0.lowercased().contains("sil") }, "\(server.requests)")
        // As every day: the app was closed, and the account is known already.
        app.terminate()
        let before = server.requests.count
        app.launch()
        search("wieder", server: server)
        let later = server.requests.dropFirst(before)
        print("ASKED AGAIN \(Array(later))")
        for path in ["/discover/suggestions", "/discover/search"] {
            XCTAssertTrue(later.contains { $0.contains(path) && $0.lowercased().contains("sil") }, "\(Array(later))")
        }
    }
}
