import Foundation

/// Apple's public example stream with made-up chapters and tracks, for the demo screens.
struct DemoPlayback: PlaybackSource {
    enum Scene: Sendable { case film, nextEpisode, failed, waitingForDisk, subtitles }

    var scene = Scene.film

    static let stream = URL(string: "https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8")!

    var memoryKey: String { "demo" }
    var autoHidesControls: Bool { false }

    func asset(for title: Title) async throws -> Int64 { 1 }

    func item(_ asset: Int64) async throws -> PlaybackItem {
        if asset == 1 { return PlaybackItem(assetID: 1, next: scene == .nextEpisode ? 2 : nil) }
        return PlaybackItem(assetID: asset, season: 1, episode: 5, unitTitle: "Die Falle")
    }

    func start(_ asset: Int64, _ request: StartRequest) async throws -> PlaybackPlan {
        switch scene {
        case .failed: throw APIError.server(status: 503, code: "storage_unavailable")
        case .waitingForDisk: throw APIError.server(status: 503, code: "storage_waking")
        default: return PlaybackPlan(sessionID: "demo", isDirect: false, resumeMs: 252_000)
        }
    }

    func address(of plan: PlaybackPlan) async throws -> URL { Self.stream }
    func report(_ session: String, _ progress: PlaybackProgress) async throws {}

    func tracks(_ asset: Int64) async throws -> PlaybackTracks {
        PlaybackTracks(
            audio: [PlaybackTrack(key: "s1", language: "de", isSelected: true), PlaybackTrack(key: "s2", language: "ja"),
                    PlaybackTrack(key: "s3", language: "en")],
            subtitles: [PlaybackTrack(key: "s4", language: "de", isSelected: scene == .subtitles),
                        PlaybackTrack(key: "s5", language: "en")])
    }

    func markers(_ asset: Int64) async throws -> [PlaybackMarker] {
        [scene == .nextEpisode ? PlaybackMarker(kind: .credits, startMs: 240_000, endMs: 600_000)
                               : PlaybackMarker(kind: .intro, startMs: 240_000, endMs: 337_000)]
    }

    func chapters(_ asset: Int64) async throws -> [PlaybackChapter] {
        [("Vorspann", 0), ("Ankunft", 90), ("Im Restaurant", 210), ("Der Angriff", 360), ("Abspann", 540)]
            .map { PlaybackChapter(startMs: Int64($0.1) * 1000, name: $0.0) }
    }

    func preview(_ asset: Int64) async -> PlaybackPreview { .titlePicture }
    func sheet(_ asset: Int64, _ number: Int) async throws -> Data { throw APIError.notFound }

    func subtitle(_ asset: Int64, key: String, atMs position: Int64) async throws -> SubtitleText {
        let lines = "Ich habe den Tisch am Fenster reserviert.\n<i>Setz dich doch.</i>"
        return SubtitleText(vtt: "WEBVTT\n\n00:00:00.000 --> 00:20:00.000\n\(lines)\n")
    }

    func chooseSubtitle(_ asset: Int64, key: String?, second: String?) async throws {}

    func preferences() async throws -> PlaybackPreferences { PlaybackPreferences() }
}
