import UIKit

/// Apple's public example stream with made-up chapters and tracks, for the demo screens.
struct DemoPlayback: PlaybackSource {
    enum Scene: Sendable { case episode, nextEpisode, failed, waitingForDisk, preparing, subtitles, twoSubtitles, hiding }

    var scene = Scene.episode

    static let stream = URL(string: "https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8")!

    var memoryKey: String { "demo" }
    /// Only the scene that shows it lets the controls go by themselves.
    var autoHidesControls: Bool { scene == .hiding }

    func asset(for title: Title) async throws -> Int64 { 1 }

    /// The demo series' episodes; its file 1 is the one that plays and file 2 follows it.
    func seasons(of title: Title) async throws -> [Season] {
        let catalog = try DemoSource().catalog()
        let pictures = ["yunasbriefe", "funkenschmiede", "glasinsel", "moorgaenger", "staubreiter", "kraehenstein", "kopierraum", "rotemasken"]
            .compactMap { id in catalog.titles.first { $0.id == id }?.backdropURL }
        let episodes = (catalog.extras["nudelladen"]?.episodes ?? []).enumerated().map { index, known in
            var episode = known
            episode.assetID = Int64(100 + index)
            if known.season == 2, known.number == 6 { episode.assetID = 1 }
            if known.season == 2, known.number == 7 { episode.assetID = 2 }
            episode.imageURL = pictures.isEmpty ? nil : pictures[index % pictures.count]
            return episode
        }
        return Set(episodes.map(\.season)).sorted().map { number in
            Season(number: number, episodes: episodes.filter { $0.season == number })
        }
    }

    func item(_ asset: Int64) async throws -> PlaybackItem {
        let catalog = try DemoSource().catalog()
        let series = catalog.titles.first { $0.id == "nudelladen" }
        var episodes: [Episode] = []
        if let series { episodes = try await seasons(of: series).flatMap(\.episodes) }
        guard let place = episodes.firstIndex(where: { $0.assetID == asset }) else { return PlaybackItem(assetID: asset) }
        let episode = episodes[place]
        let next = place + 1 < episodes.count ? episodes[place + 1].assetID : nil
        return PlaybackItem(assetID: asset, season: Decimal(episode.season), episode: episode.number,
                            unitTitle: episode.name, next: next)
    }

    func start(_ asset: Int64, _ request: StartRequest) async throws -> PlaybackPlan {
        switch scene {
        // Never answers, so the picture tests see the wait.
        case .preparing:
            try await Task.sleep(for: .seconds(3600))
            throw CancellationError()
        case .failed: throw APIError.server(status: 503, code: "storage_unavailable")
        case .waitingForDisk: throw APIError.server(status: 503, code: "storage_waking")
        default: return PlaybackPlan(sessionID: "demo", isDirect: false, resumeMs: 252_000)
        }
    }

    func address(of plan: PlaybackPlan) async throws -> URL { Self.stream }
    func report(_ session: String, _ progress: PlaybackProgress) async throws {}

    func tracks(_ asset: Int64) async throws -> PlaybackTracks {
        PlaybackTracks(
            audio: [PlaybackTrack(key: "s1", language: "de", isSelected: true, channels: 6),
                    PlaybackTrack(key: "s2", language: "ja", channels: 2), PlaybackTrack(key: "s3", language: "en", channels: 2)],
            subtitles: [PlaybackTrack(key: "s4", language: "de", isSelected: [.subtitles, .twoSubtitles, .hiding].contains(scene)),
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

    private static let chapterList = [("Vorspann", 0), ("Ankunft", 90), ("Im Nudelladen", 210), ("Der Regen", 360),
                                      ("Abspann", 540)]

    func chapters(_ asset: Int64) async throws -> [PlaybackChapter] {
        Self.chapterList
            .map { PlaybackChapter(startMs: Int64($0.1) * 1000, name: $0.0) }
    }

    /// One sheet with a small picture for every five seconds.
    private static let trickplay = Trickplay(intervalSeconds: 5, frames: 120, columns: 10, rows: 12,
                                             tileWidth: 160, tileHeight: 90)

    func preview(_ asset: Int64) async -> PlaybackPreview { .sheets(Self.trickplay) }

    /// Made from other titles' pictures, another one for each chapter.
    func sheet(_ asset: Int64, _ number: Int) async throws -> Data {
        let titles = try DemoSource().catalog().titles
        var pictures: [UIImage] = []
        for id in ["nudelladen", "moorgaenger", "funkenschmiede", "glasinsel", "yunasbriefe"] {
            if let url = titles.first(where: { $0.id == id })?.backdropURL,
               let image = await ImageStore.shared.load(url, size: CGSize(width: 320, height: 180)) {
                pictures.append(image)
            }
        }
        guard !pictures.isEmpty else { throw APIError.notFound }
        let info = Self.trickplay
        let width = CGFloat(info.tileWidth)
        let height = CGFloat(info.tileHeight)
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let size = CGSize(width: width * CGFloat(info.columns), height: height * CGFloat(info.rows))
        return UIGraphicsImageRenderer(size: size, format: format).jpegData(withCompressionQuality: 0.8) { context in
            for frame in 0..<info.frames {
                let chapter = Self.chapterList.lastIndex { $0.1 <= frame * info.intervalSeconds } ?? 0
                let picture = pictures[chapter % pictures.count]
                let tile = CGRect(x: CGFloat(frame % info.columns) * width, y: CGFloat(frame / info.columns) * height,
                                  width: width, height: height)
                let scale = max(width / picture.size.width, height / picture.size.height)
                let drawn = CGSize(width: picture.size.width * scale, height: picture.size.height * scale)
                context.cgContext.saveGState()
                context.cgContext.clip(to: tile)
                picture.draw(in: CGRect(x: tile.midX - drawn.width / 2, y: tile.midY - drawn.height / 2,
                                        width: drawn.width, height: drawn.height))
                context.cgContext.restoreGState()
            }
        }
    }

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
