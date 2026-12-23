import UIKit
import XCTest

/// Pictures of the connect pages, from their demo screens.
@MainActor
final class ConnectPictureTests: XCTestCase {
    private var isPad: Bool { UIDevice.current.userInterfaceIdiom == .pad }

    override func setUp() async throws {
        continueAfterFailure = true
    }

    private func picture(_ screen: String, _ name: String, appearance: String = "dark") {
        XCUIDevice.shared.orientation = isPad ? .landscapeLeft : .portrait
        let app = XCUIApplication()
        app.launchArguments = ["-demo", screen, "-appearance", appearance, "-AppleLanguages", "(de)", "-AppleLocale", "de_DE"]
        app.launch()
        XCTAssertTrue(app.staticTexts["pending"].firstMatch.waitForExistence(timeout: 60), "app did not start")
        // Alerts and pushed pages slide in.
        Thread.sleep(forTimeInterval: 2)
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "\(isPad ? "ipad" : "iphone")-\(name)"
        attachment.lifetime = .keepAlways
        add(attachment)
    }

    func testServer() {
        picture("connect", "verbinden-dark")
        picture("connect", "verbinden-light", appearance: "light")
        picture("connect-loading", "verbinden-laedt")
        picture("connect-error", "verbinden-fehler")
    }

    func testPairing() {
        picture("pair", "koppeln-dark")
        picture("pair", "koppeln-light", appearance: "light")
        picture("pair-expired", "koppeln-abgelaufen")
    }

    func testAccounts() {
        picture("accounts", "konten-dark")
        picture("accounts", "konten-light", appearance: "light")
        picture("accounts-signed-out", "konten-abgemeldet")
        picture("connected", "angemeldet")
        picture("sign-out", "abmelden")
    }
}
