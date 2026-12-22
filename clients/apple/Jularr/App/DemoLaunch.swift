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

    init(arguments: [String]) {
        if let index = arguments.firstIndex(of: "-demo"), index + 1 < arguments.count {
            screen = DemoScreen(rawValue: arguments[index + 1])
        } else {
            screen = nil
        }
    }
}
