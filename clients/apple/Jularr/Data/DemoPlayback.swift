import Foundation

/// Apple's public example stream with made-up chapters and tracks, for the demo screens.
struct DemoPlayback: PlaybackSource {
    enum Scene: Sendable { case film, nextEpisode, failed, waitingForDisk, subtitles, twoSubtitles }

    var scene = Scene.film

    static let stream = URL(string: "https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8")!

    var memoryKey: String { "demo" }
    var autoHidesControls: Bool { false }

    func asset(for title: Title) async throws -> Int64 { 1 }

    func item(_ asset: Int64) async throws -> PlaybackItem {
        // An episode, so the settings show every row.
        if scene == .twoSubtitles { return PlaybackItem(assetID: asset, season: 2, episode: 4, unitTitle: "Die Spur") }
        if asset == 1 { return PlaybackItem(assetID: 1, next: scene == .nextEpisode ? 2 : nil) }
        return PlaybackItem(assetID: asset, season: 2, episode: 5, unitTitle: "Die Falle")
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
            subtitles: [PlaybackTrack(key: "s4", language: "de", isSelected: scene == .subtitles || scene == .twoSubtitles),
                        PlaybackTrack(key: "s5", language: "en", isSecond: scene == .twoSubtitles)])
    }

    func markers(_ asset: Int64) async throws -> [PlaybackMarker] {
        let intro = PlaybackMarker(kind: .intro, startMs: 240_000, endMs: 337_000)
        switch scene {
        case .nextEpisode: return [PlaybackMarker(kind: .credits, startMs: 240_000, endMs: 600_000)]
        case .twoSubtitles: return [intro, PlaybackMarker(kind: .credits, startMs: 540_000, endMs: 600_000)]
        default: return [intro]
        }
    }

    func chapters(_ asset: Int64) async throws -> [PlaybackChapter] {
        [("Vorspann", 0), ("Ankunft", 90), ("Im Restaurant", 210), ("Der Angriff", 360), ("Abspann", 540)]
            .map { PlaybackChapter(startMs: Int64($0.1) * 1000, name: $0.0) }
    }

    func preview(_ asset: Int64) async -> PlaybackPreview { .titlePicture }
    func sheet(_ asset: Int64, _ number: Int) async throws -> Data { throw APIError.notFound }

    func subtitle(_ asset: Int64, key: String, atMs position: Int64) async throws -> SubtitleText {
        let lines = key == "s5" ? "I booked the table by the window."
            : "Ich habe den Tisch am Fenster reserviert.\n<i>Setz dich doch.</i>"
        return SubtitleText(vtt: "WEBVTT\n\n00:00:00.000 --> 00:20:00.000\n\(lines)\n")
    }

    func chooseSubtitle(_ asset: Int64, key: String?, second: String?) async throws {}

    func preferences() async throws -> PlaybackPreferences { PlaybackPreferences() }
    func savePreferences(_ preferences: PlaybackPreferences) async throws {}
    func saveSpeed(_ speed: Double) async throws {}

    func facts(_ session: String) async throws -> PlaybackFacts {
        PlaybackFacts(playbackModeTypeId: 2, container: "mkv", bitRate: 8_200_000, videoCodec: "h264", videoWidth: 1920,
                      videoHeight: 1080, audioCodec: "aac", audioChannels: 6, audioLanguage: "de", copyVideo: true, copyAudio: true)
    }

    func resetAudioSync(_ asset: Int64) async throws {}
    func saveSubtitleSync(_ asset: Int64, key: String, offsetMs: Int64, tempo: Double) async throws {}
    func resetSubtitleSync(_ asset: Int64, key: String) async throws {}
}
