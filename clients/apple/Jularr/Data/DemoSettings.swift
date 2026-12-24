import Foundation

/// The demo's settings. Every change succeeds and is forgotten.
struct DemoSettings: SettingsSource {
    /// What the picture tests want to see instead of the usual answers.
    enum Trouble: Sendable { case empty, failed }

    var trouble: Trouble?

    func preferences() async throws -> PlaybackPreferences {
        if trouble == .failed { throw APIError.unreachable }
        var preferences = PlaybackPreferences()
        preferences.audioLanguage = "de"
        preferences.subtitleLanguage = "de"
        preferences.autoplayNext = true
        return preferences
    }

    func savePreferences(_ preferences: PlaybackPreferences) async throws {}

    func sessions() async throws -> [DeviceSession] {
        if trouble == .failed { throw APIError.unreachable }
        func day(_ number: Int) -> Date { Date(timeIntervalSince1970: 1_796_083_200 + Double(number) * 86_400) }
        let this = DeviceSession(id: "demo-this", createdAt: day(20), isCurrent: true, deviceName: "iPhone", platform: "iOS")
        if trouble == .empty { return [this] }
        return [this,
                DeviceSession(id: "demo-tv", createdAt: day(13), isCurrent: false, deviceName: "Wohnzimmer", platform: "AndroidTV"),
                DeviceSession(id: "demo-browser", createdAt: day(1), isCurrent: false)]
    }

    func endSession(_ id: String) async throws {}

    func statistics(_ range: StatisticsRange) async throws -> ViewingStatistics {
        if trouble == .failed { throw APIError.unreachable }
        if trouble == .empty { return ViewingStatistics() }
        let factor = range == .week ? 1 : range == .month ? 4 : 40
        let hour: Int64 = 3_600_000
        return ViewingStatistics(
            watchedMs: Int64(factor) * (7 * hour + hour / 3),
            completed: [.init(mediaTypeID: 1, count: 2 * factor), .init(mediaTypeID: 2, count: 11 * factor)],
            top: [.init(id: 1, title: "Violet Evergarden", durationMs: Int64(factor) * 3 * hour),
                  .init(id: 2, title: "Dark", durationMs: Int64(factor) * 2 * hour),
                  .init(id: 3, title: "Interstellar", durationMs: Int64(factor) * hour * 3 / 2),
                  .init(id: 4, title: "Stranger Things", durationMs: Int64(factor) * hour / 2)])
    }
}
