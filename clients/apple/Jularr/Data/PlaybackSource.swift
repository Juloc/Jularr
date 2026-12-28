import Foundation

struct SubtitleText: Sendable, Equatable {
    var vtt: String
    /// Set while the server has only read a part: how far it reaches.
    var untilMs: Int64?
}

/// What the player needs: the account's server, or the demo.
protocol PlaybackSource: Sendable {
    /// Tells this server apart in what the app remembers while it runs.
    var memoryKey: String { get }
    /// The demo's controls stay, so the picture tests see them.
    var autoHidesControls: Bool { get }

    /// The file a title plays when the viewer named none.
    func asset(for title: Title) async throws -> Int64
    func item(_ asset: Int64) async throws -> PlaybackItem
    /// A series' episodes, as its page reads them.
    func seasons(of title: Title) async throws -> [Season]
    func start(_ asset: Int64, _ request: StartRequest) async throws -> PlaybackPlan
    /// An address the player opens without a header.
    func address(of plan: PlaybackPlan) async throws -> URL
    func report(_ session: String, _ progress: PlaybackProgress) async throws

    func tracks(_ asset: Int64) async throws -> PlaybackTracks
    func markers(_ asset: Int64) async throws -> [PlaybackMarker]
    func chapters(_ asset: Int64) async throws -> [PlaybackChapter]
    func preview(_ asset: Int64) async -> PlaybackPreview
    func sheet(_ asset: Int64, _ number: Int) async throws -> Data
    func subtitle(_ asset: Int64, key: String, atMs position: Int64) async throws -> SubtitleText
    /// Nil is off.
    func chooseSubtitle(_ asset: Int64, key: String?, second: String?) async throws
    func preferences() async throws -> PlaybackPreferences
    /// Replaces all of the profile's playback choices.
    func savePreferences(_ preferences: PlaybackPreferences) async throws
    func saveSpeed(_ speed: Double) async throws
    /// What the session is made of.
    func facts(_ session: String) async throws -> PlaybackFacts
    /// Forgets the sound shift the server remembered for the file.
    func resetAudioSync(_ asset: Int64) async throws
    func saveSubtitleSync(_ asset: Int64, key: String, offsetMs: Int64, tempo: Double) async throws
    func resetSubtitleSync(_ asset: Int64, key: String) async throws
}

extension PlaybackSource {
    var autoHidesControls: Bool { true }
    func seasons(of title: Title) async throws -> [Season] { [] }
}
