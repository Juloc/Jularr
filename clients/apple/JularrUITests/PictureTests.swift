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

    private func open(_ screen: String, appearance: String = "dark", landscape: Bool = false, width: Int? = nil) {
        XCUIDevice.shared.orientation = landscape || isPad ? .landscapeLeft : .portrait
        app = XCUIApplication()
        app.launchArguments = ["-demo", screen, "-appearance", appearance, "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
        if let width { app.launchArguments += ["-demo-width", "\(width)"] }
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

    /// The ring of a running download: on the button (searching, loading, done), in the list and on a cover.
    func testDownloadStates() {
        for state in ["missing", "searching", "loading", "notgerman", "nowhere"] {
            open("film-\(state)")
            picture("film-\(state)")
        }
        for state in ["missing", "searching", "loading"] {
            open("film-\(state)", appearance: "light")
            picture("film-\(state)-light")
        }
        for appearance in ["dark", "light"] {
            open("film", appearance: appearance)
            picture("film-fertig-\(appearance)")
            open("requested", appearance: appearance)
            picture("angefragt-\(appearance)")
            // The requested row of the start page, where the ring lies on the cover.
            open("start", appearance: appearance)
            let cover = app.buttons["cover-godzilla"].firstMatch
            for _ in 0..<4 where !(cover.exists && cover.isHittable) {
                app.swipeUp()
                waitUntilLoaded()
            }
            XCTAssertTrue(cover.exists, "no cover of the loading title")
            picture("cover-ring-\(appearance)")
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
        both("watchlist", "favoriten")
        both("watchlist-empty", "favoriten-leer")
    }

    func testSearch() {
        both("search", "suche")
        both("search-hits", "suche-treffer")
        both("search-nothing", "suche-nichts")
    }

    /// Search, favorites, Top 10 and the library are pictured by their own tests.
    func testSimilarTitles() {
        for appearance in ["dark", "light"] {
            open("film", appearance: appearance)
            app.swipeUp()
            waitUntilLoaded()
            picture("aehnliche-titel-\(appearance)")
        }
    }

    /// The heart fills and nothing opens; the cover beside it still plays the title.
    func testHeart() {
        open("search-hits")
        let heart = app.buttons["heart-panem"].firstMatch
        tap("heart-panem")
        XCTAssertEqual(heart.label, "Aus Favoriten entfernen")
        XCTAssertFalse(app.sliders.firstMatch.exists, "the heart opened the player")
        XCTAssertTrue(app.buttons["cover-panem"].firstMatch.exists, "the heart opened a page")
        picture("suche-favorit-gesetzt")
        tap("cover-panem")
        XCTAssertTrue(app.sliders.firstMatch.waitForExistence(timeout: 10))
    }

    func testPerson() {
        both("person", "person")
        for state in ["loading", "empty", "error"] {
            open("person-\(state)")
            picture("person-\(state)")
        }
    }

    func testSettings() {
        both("settings", "einstellungen")
        both("settings-look", "einstellungen-darstellung")
        both("settings-playback", "einstellungen-wiedergabe")
        both("settings-languages", "einstellungen-sprachen")
        both("settings-subtitles", "einstellungen-untertitel")
    }

    func testSettingsAccount() {
        both("settings-devices", "einstellungen-geraete")
        both("settings-statistics", "einstellungen-statistik")
        both("settings-info", "einstellungen-info")
    }

    func testSettingsStates() {
        for state in ["playback-error", "devices-alone", "devices-error", "statistics-empty", "statistics-error"] {
            open("settings-\(state)")
            picture("einstellungen-\(state)")
        }
        open("settings")
        tap("settings-sign-out")
        picture("einstellungen-abmelden")
        open("settings-devices")
        tap("session-end-demo-tv")
        picture("einstellungen-geraet-abmelden")
    }

    /// Waits for the button, scrolls to it where it is below, and lets what it opens arrive.
    private func tap(_ identifier: String) {
        let button = app.buttons[identifier].firstMatch
        XCTAssertTrue(button.waitForExistence(timeout: 10), identifier)
        for _ in 0..<3 where !button.isHittable { app.swipeUp() }
        button.tap()
        Thread.sleep(forTimeInterval: 1.5)
    }

    private func back() {
        tap("BackButton")
    }

    func testAccentAndPerson() {
        open("library")
        tap("account-menu")
        // Menu entries do not always carry their own identifier; the symbol's name is there then.
        let settings = app.buttons["menu-settings"].firstMatch
        tap(settings.waitForExistence(timeout: 3) ? "menu-settings" : "gearshape")
        tap("settings-look")
        tap("accent-violet")
        XCTAssertTrue(app.buttons["accent-violet"].firstMatch.isSelected)
        back()
        tap("settings-close")
        tap("title-hailmary")
        tap("person-Ryan Gosling")
        XCTAssertTrue(app.staticTexts["person-name"].waitForExistence(timeout: 10))
        back()
        XCTAssertTrue(app.buttons["person-Ryan Gosling"].waitForExistence(timeout: 10))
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

    /// The knob goes where the finger lets go, not to the next chapter's start (6:00 or 9:00).
    func testSliderMovesFreely() {
        open("player", landscape: true)
        let slider = app.sliders.firstMatch
        XCTAssertTrue(slider.waitForExistence(timeout: 10))
        slider.adjust(toNormalizedSliderPosition: 0.75)
        Thread.sleep(forTimeInterval: 2)
        let label = app.staticTexts["player-time"].label
        let parts = label.components(separatedBy: " / ")
        let clock = parts[0].split(separator: ":").compactMap { Int($0) }
        let seconds = clock.reduce(0) { $0 * 60 + $1 }
        XCTAssertEqual(parts.last, "10:00", label)
        XCTAssertTrue((420...480).contains(seconds), label)
    }

    /// The pages in a window as narrow as beside another app on an iPad.
    private func narrow(_ prefix: String, width: Int) throws {
        try XCTSkipUnless(isPad, "only an iPad has narrow windows")
        let pages = [("start", "start"), ("library", "bibliothek"), ("search-hits", "suche-treffer"), ("series", "serie"),
                     ("film-loading", "film-loading"), ("person", "person"), ("settings", "einstellungen"),
                     ("player", "player"), ("player-next", "player-naechste-folge")]
        for (screen, name) in pages {
            open(screen, width: width)
            // The player's first window has no size of its own; its picture shows the width.
            if !screen.hasPrefix("player") {
                XCTAssertEqual(app.windows.firstMatch.frame.width, CGFloat(width), accuracy: 1, screen)
            }
            picture("\(prefix)-\(name)")
            if screen == "start" || screen == "series" {
                // The app's middle is beside the narrow window, so the swipe goes to the window.
                app.windows.firstMatch.swipeUp()
                waitUntilLoaded()
                picture("\(prefix)-\(name)-unten")
            }
        }
    }

    func testNarrowThird() throws {
        try narrow("schmal", width: 375)
    }

    func testNarrowHalf() throws {
        try narrow("halb", width: 590)
    }

    /// The settings are opened by their button, over an episode with two subtitles.
    private func openSettings() {
        open("player-two-subtitles")
        let gear = app.buttons["player-settings"]
        XCTAssertTrue(gear.waitForExistence(timeout: 10))
        gear.tap()
        Thread.sleep(forTimeInterval: 1.5)
    }

    private func openSettingsPage(_ identifier: String) {
        openSettings()
        let row = app.buttons[identifier]
        if !row.waitForExistence(timeout: 5) || !row.isHittable { app.swipeUp() }
        row.tap()
        Thread.sleep(forTimeInterval: 1.5)
    }

    func testPlayerSettings() {
        open("player-two-subtitles", landscape: true)
        // On a phone held sideways the second line comes only when the buttons are gone.
        if !isPad { app.coordinate(withNormalizedOffset: CGVector(dx: 0.25, dy: 0.3)).tap() }
        XCTAssertTrue(app.staticTexts["subtitles-second"].waitForExistence(timeout: 10))
        picture("player-zwei-untertitel")
        openSettings()
        picture("player-einstellungen")
        app.swipeUp()
        Thread.sleep(forTimeInterval: 1)
        picture("player-einstellungen-unten")
        openSettingsPage("settings-sync")
        picture("player-ton-synchronisieren")
        openSettingsPage("settings-style")
        picture("player-untertitel-stil")
    }
}
