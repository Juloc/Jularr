import SwiftUI

/// The screen asked for with the launch argument `-demo <screen>`. Without it the app shows no demo data.
enum DemoScreen: String, Sendable {
    case start, series, film, requested
    case filmMissing = "film-missing", filmSearching = "film-searching", filmLoading = "film-loading"
    case filmNotGerman = "film-notgerman", filmNowhere = "film-nowhere"
    case downloadParts = "download-parts"
    case playerA = "player-a", playerB = "player-b", playerScrub = "player-b-scrub"
}

struct DemoLaunch: Sendable {
    let screen: DemoScreen?
    /// `-appearance light|dark`, so the picture tests do not depend on the simulator setting.
    let appearance: UIUserInterfaceStyle

    init(arguments: [String]) {
        if let index = arguments.firstIndex(of: "-demo"), index + 1 < arguments.count {
            screen = DemoScreen(rawValue: arguments[index + 1])
        } else {
            screen = nil
        }
        appearance = switch arguments.firstIndex(of: "-appearance").flatMap({ arguments.indices.contains($0 + 1) ? arguments[$0 + 1] : nil }) {
        case "light": .light
        case "dark": .dark
        default: .unspecified
        }
    }
}
