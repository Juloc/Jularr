import SwiftUI

/// The screen asked for with the launch argument `-demo <screen>`. Without it the app shows no demo data.
enum DemoScreen: String, Sendable {
    case start, series, film, requested
    case filmMissing = "film-missing", filmSearching = "film-searching", filmLoading = "film-loading"
    case filmNotGerman = "film-notgerman", filmNowhere = "film-nowhere"
    case library, libraryFilter = "library-filter", libraryFiltered = "library-filtered"
    case libraryNothing = "library-nothing", libraryEmpty = "library-empty"
    case watchlist, watchlistEmpty = "watchlist-empty"
    case search, searchHits = "search-hits", searchNothing = "search-nothing"
    case person, personLoading = "person-loading", personEmpty = "person-empty", personError = "person-error"
    case settings, settingsLook = "settings-look", settingsPlayback = "settings-playback"
    case settingsPlaybackError = "settings-playback-error", settingsLanguages = "settings-languages"
    case settingsSubtitles = "settings-subtitles", settingsDevices = "settings-devices"
    case settingsDevicesAlone = "settings-devices-alone", settingsDevicesError = "settings-devices-error"
    case settingsStatistics = "settings-statistics", settingsStatisticsEmpty = "settings-statistics-empty"
    case settingsStatisticsError = "settings-statistics-error", settingsInfo = "settings-info"
    case player, playerScrub = "player-scrub", playerNext = "player-next", playerFailed = "player-failed"
    case playerDisk = "player-disk", playerSubtitles = "player-subtitles", playerTwoSubtitles = "player-two-subtitles"
    case playerPreparing = "player-preparing", playerReloading = "player-reloading", playerHiding = "player-hiding"
}

extension DemoScreen {
    var person: CastMember? {
        let id: String
        switch self {
        case .person: id = "Mara Ellingsen"
        case .personLoading: id = "demo-loading"
        case .personEmpty: id = "demo-empty"
        case .personError: id = "demo-error"
        default: return nil
        }
        return CastMember(id: id, name: "Mara Ellingsen", role: "Kommandantin Voss", roleID: PersonRole.actor.rawValue)
    }

    /// Nil for a screen without the settings.
    var settingsPath: [SettingsRoute]? {
        switch self {
        case .settings: []
        case .settingsLook: [.look]
        case .settingsPlayback, .settingsPlaybackError: [.playback]
        case .settingsLanguages: [.languages]
        case .settingsSubtitles: [.languages, .subtitleStyle]
        case .settingsDevices, .settingsDevicesAlone, .settingsDevicesError: [.devices]
        case .settingsStatistics, .settingsStatisticsEmpty, .settingsStatisticsError: [.statistics]
        case .settingsInfo: [.info]
        default: nil
        }
    }

    var trouble: DemoSettings.Trouble? {
        switch self {
        case .settingsPlaybackError, .settingsDevicesError, .settingsStatisticsError: .failed
        case .settingsDevicesAlone, .settingsStatisticsEmpty: .empty
        default: nil
        }
    }
}

struct DemoLaunch: Sendable {
    let screen: DemoScreen?
    /// `-appearance light|dark`, so the picture tests do not depend on the simulator setting.
    let appearance: ColorScheme?
    /// `-demo-width <points>`, only with `-demo`: the window is that narrow, as beside another app on an iPad.
    let width: CGFloat?

    init(arguments: [String]) {
        if let index = arguments.firstIndex(of: "-demo"), index + 1 < arguments.count {
            screen = DemoScreen(rawValue: arguments[index + 1])
        } else {
            screen = nil
        }
        func value(of name: String) -> String? {
            arguments.firstIndex(of: name).flatMap { arguments.indices.contains($0 + 1) ? arguments[$0 + 1] : nil }
        }
        appearance = switch value(of: "-appearance") {
        case "light": .light
        case "dark": .dark
        default: nil
        }
        width = screen == nil ? nil : value(of: "-demo-width").flatMap { Double($0) }.map { CGFloat($0) }
    }
}
