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
        let cover = app.buttons["cover-nudelladen"]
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
            let cover = app.buttons["cover-kupferwald"].firstMatch
            // Clear of the tab bar, not only somewhere on the page.
            for _ in 0..<4 where !(cover.exists && cover.isHittable && cover.frame.maxY < app.frame.maxY - 120) {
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
        let heart = app.buttons["heart-neunlaternen"].firstMatch
        tap("heart-neunlaternen")
        XCTAssertEqual(heart.label, "Aus Favoriten entfernen")
        XCTAssertFalse(app.sliders.firstMatch.exists, "the heart opened the player")
        XCTAssertTrue(app.buttons["cover-neunlaternen"].firstMatch.exists, "the heart opened a page")
        picture("suche-favorit-gesetzt")
        tap("cover-neunlaternen")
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
        tap("title-umlaufbahn")
        tap("person-Mara Ellingsen")
        XCTAssertTrue(app.staticTexts["person-name"].waitForExistence(timeout: 10))
        back()
        XCTAssertTrue(app.buttons["person-Mara Ellingsen"].waitForExistence(timeout: 10))
    }

    func testPlayer() {
        open("player", landscape: true)
        picture("player-laeuft")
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

    private func element(_ identifier: String) -> XCUIElement {
        app.descendants(matching: .any).matching(identifier: identifier).firstMatch
    }

    /// Waits for the button, moves the row of choices where it is out of sight, and lets what it opens arrive.
    private func press(_ identifier: String) {
        let button = app.buttons[identifier].firstMatch
        XCTAssertTrue(button.waitForExistence(timeout: 10), identifier)
        for _ in 0..<3 where !button.isHittable {
            // By places on the screen: a button out of sight cannot be swiped itself. A narrow row starts at its
            // left end and follows an open panel, so the button may be off either side.
            let middle = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0))
                .withOffset(CGVector(dx: 0, dy: button.frame.midY))
            let way: CGFloat = button.frame.midX > app.frame.midX ? -250 : 250
            middle.press(forDuration: 0.05, thenDragTo: middle.withOffset(CGVector(dx: way, dy: 0)))
            Thread.sleep(forTimeInterval: 1)
        }
        button.tap()
        Thread.sleep(forTimeInterval: 1.5)
    }

    /// The button of the open panel lies wholly inside what is seen of the row.
    private func inSight(_ identifier: String) {
        let row = element("player-row").frame
        let button = app.buttons[identifier].firstMatch.frame
        XCTAssertGreaterThanOrEqual(button.minX, row.minX - 1, "\(identifier) is cut at the left")
        XCTAssertLessThanOrEqual(button.maxX, row.maxX + 1, "\(identifier) is cut at the right")
    }

    private func turn(landscape: Bool) {
        XCUIDevice.shared.orientation = landscape ? .landscapeLeft : .portrait
        Thread.sleep(forTimeInterval: 2)
    }

    /// Every panel of the player, in one window position.
    private func panels(landscape: Bool) {
        let way = landscape ? "quer" : "hoch"
        func shot(_ name: String) { picture("player-\(way)-\(name)") }
        func start() {
            open("player-two-subtitles", landscape: landscape)
            turn(landscape: landscape)
            waitUntilLoaded()
        }
        start()
        shot("bedienung")
        // The row starts at its left end, also after the screen was turned.
        inSight("player-episodes")
        press("player-episodes")
        Thread.sleep(forTimeInterval: 2)
        XCTAssertTrue(element("episode-2-4").waitForExistence(timeout: 10))
        shot("folgen")
        if landscape { inSight("player-episodes") }
        press("panel-close")
        press("player-audio")
        XCTAssertTrue(element("audio-s2").waitForExistence(timeout: 10))
        shot("ton")
        if landscape { inSight("player-audio") }
        press("panel-adjust")
        shot("anpassen")
        start()
        press("player-subtitles")
        XCTAssertTrue(element("subtitle-s4").waitForExistence(timeout: 10))
        shot("untertitel")
        if landscape { inSight("player-subtitles") }
        let look = app.buttons["panel-style"].firstMatch
        for _ in 0..<3 where !(look.exists && look.isHittable) { element("subtitle-off").swipeUp() }
        look.tap()
        Thread.sleep(forTimeInterval: 1.5)
        shot("aussehen")
        start()
        press("player-speed")
        shot("tempo")
        if landscape { inSight("player-speed") }
        press("panel-close")
        press("player-quality")
        shot("qualitaet")
        if landscape { inSight("player-quality") }
        press("panel-close")
        press("player-settings")
        shot("zahnrad")
        press("panel-close")
        press("player-chapters")
        Thread.sleep(forTimeInterval: 2)
        XCTAssertTrue(element("chapter-0").waitForExistence(timeout: 10))
        shot("kapitel")
        press("chapters-close")
        XCTAssertTrue(app.sliders.firstMatch.exists)
    }

    func testPlayerPanelsUpright() {
        panels(landscape: false)
    }

    func testPlayerPanelsSideways() {
        panels(landscape: true)
    }

    /// Swipe up in the lower half opens the chapters, a swipe down closes them and only them.
    func testPlayerSwipes() {
        open("player", landscape: true)
        // The app, not its first window: on the iPad that one can have no size.
        let screen: XCUIElement = app
        func drag(from: Double, to: Double) {
            screen.coordinate(withNormalizedOffset: CGVector(dx: 0.3, dy: from))
                .press(forDuration: 0.05, thenDragTo: screen.coordinate(withNormalizedOffset: CGVector(dx: 0.3, dy: to)))
            Thread.sleep(forTimeInterval: 1.5)
        }
        drag(from: 0.65, to: 0.3)
        XCTAssertTrue(element("chapter-0").waitForExistence(timeout: 5), "swipe up did not open the chapters")
        drag(from: 0.2, to: 0.6)
        XCTAssertFalse(element("chapter-0").exists, "swipe down did not close the chapters")
        XCTAssertTrue(app.sliders.firstMatch.exists, "swipe down closed the player too")
    }

    /// A phone held sideways: the subtitles stand above the play buttons only while the controls are up.
    func testPlayerSubtitlePlace() throws {
        try XCTSkipIf(isPad, "only a phone held sideways moves them")
        open("player-subtitles", landscape: true)
        let line = element("subtitles")
        XCTAssertTrue(line.waitForExistence(timeout: 10))
        let middle = app.frame.midY
        func tapBeside() {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.15, dy: 0.45)).tap()
            Thread.sleep(forTimeInterval: 1.5)
        }
        XCTAssertLessThan(line.frame.midY, middle, "with the controls up")
        tapBeside()
        XCTAssertGreaterThan(line.frame.midY, middle, "with the controls hidden")
        picture("player-quer-untertitel-unten")
        tapBeside()
        XCTAssertLessThan(line.frame.midY, middle, "with the controls up again")
        // Untouched, the controls go after three seconds and the subtitles come down with them.
        open("player-hiding", landscape: true)
        let end = Date().addingTimeInterval(20)
        while Date() < end && !(line.exists && line.frame.midY > middle) { Thread.sleep(forTimeInterval: 0.5) }
        XCTAssertGreaterThan(line.frame.midY, middle, "after the controls went by themselves")
    }

    /// The sentence that comes after a few seconds of waiting.
    func testPlayerWaiting() {
        for landscape in [false, true] {
            let way = landscape ? "quer" : "hoch"
            for (screen, name) in [("player-preparing", "warten-start"), ("player-reloading", "warten-mitte")] {
                XCUIDevice.shared.orientation = landscape ? .landscapeLeft : .portrait
                app = XCUIApplication()
                app.launchArguments = ["-demo", screen, "-appearance", "dark", "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
                app.launch()
                turn(landscape: landscape)
                XCTAssertTrue(element("player-waiting").waitForExistence(timeout: 30), screen)
                picture("player-\(way)-\(name)")
            }
        }
    }

    /// The player as upright as the phone's other pages, and the next episode's card.
    func testPlayerUpright() {
        open("player")
        turn(landscape: false)
        picture("player-hoch")
        open("player-next")
        turn(landscape: false)
        picture("player-hoch-naechste-folge")
    }

    func testPlayerSubtitles() {
        open("player-two-subtitles", landscape: true)
        // On a phone held sideways the second line comes only when the buttons are gone.
        if !isPad { app.coordinate(withNormalizedOffset: CGVector(dx: 0.25, dy: 0.3)).tap() }
        XCTAssertTrue(app.staticTexts["subtitles-second"].waitForExistence(timeout: 10))
        picture("player-zwei-untertitel")
    }
}
