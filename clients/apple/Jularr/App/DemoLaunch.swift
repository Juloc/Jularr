import SwiftUI

/// The screen asked for with the launch argument `-demo <screen>`. Without it the app shows no demo data.
enum DemoScreen: String, Sendable {
    case start, series, film, requested
    case filmMissing = "film-missing", filmSearching = "film-searching", filmLoading = "film-loading"
    case filmNotGerman = "film-notgerman", filmNowhere = "film-nowhere"
    case downloadParts = "download-parts"
    case library, libraryFilter = "library-filter", libraryFiltered = "library-filtered"
    case libraryNothing = "library-nothing", libraryEmpty = "library-empty"
    case watchlist, watchlistEmpty = "watchlist-empty"
    case search, searchHits = "search-hits", searchNothing = "search-nothing"
    case player, playerScrub = "player-scrub", playerNext = "player-next", playerFailed = "player-failed"
    case playerDisk = "player-disk", playerSubtitles = "player-subtitles", playerTwoSubtitles = "player-two-subtitles"
}

struct DemoLaunch: Sendable {
    let screen: DemoScreen?
    /// `-appearance light|dark`, so the picture tests do not depend on the simulator setting.
    let appearance: ColorScheme?

    init(arguments: [String]) {
        if let index = arguments.firstIndex(of: "-demo"), index + 1 < arguments.count {
            screen = DemoScreen(rawValue: arguments[index + 1])
        } else {
            screen = nil
        }
        appearance = switch arguments.firstIndex(of: "-appearance").flatMap({ arguments.indices.contains($0 + 1) ? arguments[$0 + 1] : nil }) {
        case "light": .light
        case "dark": .dark
        default: nil
        }
    }
}
