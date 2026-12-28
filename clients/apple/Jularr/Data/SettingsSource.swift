/// What the settings read and change: on the account's server, or in the demo.
protocol SettingsSource: Sendable {
    func preferences() async throws -> PlaybackPreferences
    /// Replaces all of the profile's playback choices.
    func savePreferences(_ preferences: PlaybackPreferences) async throws
    func sessions() async throws -> [DeviceSession]
    /// Signs another device out.
    func endSession(_ id: String) async throws
    func statistics(_ range: StatisticsRange) async throws -> ViewingStatistics
}
