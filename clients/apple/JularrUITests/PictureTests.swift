import UIKit
import XCTest

/// Opens every demo screen and keeps a picture of it. Waits until pictures and video are there.
@MainActor
final class PictureTests: XCTestCase {
    private var app: XCUIApplication!

    private var isPad: Bool { UIDevice.current.userInterfaceIdiom == .pad }

    override func setUp() async throws {
        continueAfterFailure = true
    }

    private func open(_ screen: String, appearance: XCUIDevice.Appearance = .dark, landscape: Bool = false) {
        XCUIDevice.shared.appearance = appearance
        XCUIDevice.shared.orientation = landscape || isPad ? .landscapeLeft : .portrait
        app = XCUIApplication()
        app.launchArguments = ["-demo", screen, "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
        app.launch()
        XCTAssertTrue(app.staticTexts["pending"].waitForExistence(timeout: 60), "app did not start")
        waitUntilLoaded()
    }

    /// Loaded means: nothing on its way for two looks in a row.
    private func waitUntilLoaded() {
        let pending = app.staticTexts["pending"]
        var quiet = 0
        let end = Date().addingTimeInterval(60)
        while quiet < 3 && Date() < end {
            quiet = pending.label == "0" ? quiet + 1 : 0
            Thread.sleep(forTimeInterval: 0.5)
        }
        if quiet < 3 { XCTContext.runActivity(named: "still loading: \(pending.label)") { _ in } }
    }

    private func picture(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "\(isPad ? "ipad" : "iphone")-\(name)"
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    func testStart() {
        open("start")
        picture("start-dark")
        app.swipeUp()
        waitUntilLoaded()
        picture("start-unten-dark")
        open("start", appearance: .light)
        picture("start-light")
    }

    func testContextMenu() {
        open("start")
        let cover = app.buttons["cover-devil"]
        XCTAssertTrue(cover.waitForExistence(timeout: 10))
        if !cover.isHittable { app.swipeUp() }
        cover.press(forDuration: 1.3)
        Thread.sleep(forTimeInterval: 1.5)
        picture("start-halten")
    }

    func testDetails() {
        open("film")
        picture("film-dark")
        open("film", appearance: .light)
        picture("film-light")
        open("series")
        picture("serie-dark")
        app.swipeUp()
        waitUntilLoaded()
        picture("serie-unten-dark")
    }

    func testDownloadStates() {
        for state in ["missing", "searching", "loading", "notgerman", "nowhere"] {
            open("film-\(state)")
            picture("film-\(state)")
        }
        open("requested")
        picture("angefragt")
    }

    func testDownloadParts() {
        for appearance in [XCUIDevice.Appearance.dark, .light] {
            let suffix = appearance == .dark ? "dark" : "light"
            open("download-parts", appearance: appearance)
            picture("teile-\(suffix)")
            app.swipeUp()
            Thread.sleep(forTimeInterval: 1)
            picture("teile-unten-\(suffix)")
        }
    }

    /// The system's controls hide while playing, so a tap brings them back before the picture.
    func testPlayerApple() {
        open("player-a", landscape: true)
        Thread.sleep(forTimeInterval: 6)
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3)).tap()
        Thread.sleep(forTimeInterval: 1)
        picture("player-a")
    }

    func testPlayerOwn() {
        open("player-b", landscape: true)
        picture("player-b")
        open("player-b-scrub", landscape: true)
        picture("player-b-spulen")
    }
}
