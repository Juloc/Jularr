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

    private func open(_ screen: String, appearance: String = "dark", landscape: Bool = false) {
        XCUIDevice.shared.orientation = landscape || isPad ? .landscapeLeft : .portrait
        app = XCUIApplication()
        app.launchArguments = ["-demo", screen, "-appearance", appearance, "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
        app.launch()
        XCTAssertTrue(app.staticTexts["pending"].firstMatch.waitForExistence(timeout: 60), "app did not start")
        waitUntilLoaded()
    }

    /// Loaded means: nothing on its way for two looks in a row.
    private func waitUntilLoaded() {
        let pending = app.staticTexts["pending"].firstMatch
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
        open("start", appearance: "light")
        picture("start-light")
        app.swipeUp()
        waitUntilLoaded()
        picture("start-unten-light")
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
        open("film", appearance: "light")
        picture("film-light")
        open("series")
        picture("serie-dark")
        open("series", appearance: "light")
        picture("serie-light")
        open("series")
        app.swipeUp()
        waitUntilLoaded()
        picture("serie-unten-dark")
    }

    func testDownloadStates() {
        for state in ["missing", "searching", "loading", "notgerman", "nowhere"] {
            open("film-\(state)")
            picture("film-\(state)")
        }
        for state in ["missing", "loading"] {
            open("film-\(state)", appearance: "light")
            picture("film-\(state)-light")
        }
        open("requested")
        picture("angefragt")
    }

    func testDownloadParts() {
        for suffix in ["dark", "light"] {
            open("download-parts", appearance: suffix)
            picture("teile-\(suffix)")
            app.swipeUp()
            Thread.sleep(forTimeInterval: 1)
            picture("teile-unten-\(suffix)")
        }
    }

    private func both(_ screen: String, _ name: String) {
        for appearance in ["dark", "light"] {
            open(screen, appearance: appearance)
            picture("\(name)-\(appearance)")
        }
    }

    func testLibrary() {
        both("library", "bibliothek")
        both("library-filter", "bibliothek-filter")
        both("library-filtered", "bibliothek-gefiltert")
        both("library-empty", "bibliothek-leer")
        open("library-nothing")
        picture("bibliothek-nichts-dark")
    }

    func testWatchlist() {
        both("watchlist", "merkliste")
        both("watchlist-empty", "merkliste-leer")
    }

    func testSearch() {
        both("search", "suche")
        both("search-hits", "suche-treffer")
        both("search-nothing", "suche-nichts")
    }

    func testPlayer() {
        open("player", landscape: true)
        picture("player")
        open("player-scrub", landscape: true)
        picture("player-spulen")
        open("player-next", landscape: true)
        picture("player-naechste-folge")
        open("player-failed", landscape: true)
        picture("player-fehler")
        open("player-disk", landscape: true)
        picture("player-speicher-wecken")
        open("player-subtitles", landscape: true)
        XCTAssertTrue(app.staticTexts["subtitles"].waitForExistence(timeout: 10))
        picture("player-untertitel")
    }
}
