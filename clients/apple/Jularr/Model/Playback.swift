import Foundation

/// The file that plays and its neighbours.
struct PlaybackItem: Sendable, Equatable {
    var assetID: Int64
    var season: Decimal?
    var episode: Decimal?
    var unitTitle: String?
    var next: Int64?
}

/// What this device can play, sent at the start of a session.
struct StartRequest: Sendable, Equatable, Encodable {
    /// "hls-fmp4": the server may copy an MKV's video instead of encoding it again. Older servers ignore it. A file that
    /// did not play is asked for with "hls" alone, which every device plays.
    var containers = ["mp4", "hls", "hls-fmp4"]
    var videoCodecs = ["h264", "hevc"]
    var audioCodecs = ["aac", "mp3", "ac3", "eac3"]
    /// Nil leaves the sound track to the server.
    var audioStreamIndex: Int?
    /// Nil means stereo.
    var maxAudioChannels: Int?
    /// Nil follows the device's setting on the server.
    var quality: Int?
    /// Nil keeps what the server remembered for the file.
    var audioOffsetMs: Int?
    var audioTempo: Double?

    static func channels(output: Int) -> Int? { output > 2 ? min(output, 8) : nil }
}

struct PlaybackPlan: Sendable, Equatable {
    var sessionID: String
    /// The file as it is; otherwise the server converts it to HLS.
    var isDirect: Bool
    var resumeMs: Int64
    var durationMs: Int64?
    var audioStreamIndex: Int?
    /// The sound's shift and tempo this session applies.
    var audioOffsetMs = 0
    var audioTempo = 1.0
}

struct PlaybackProgress: Sendable, Equatable, Encodable {
    var positionMs: Int64
    var durationMs: Int64?
    var isEnded: Bool
    var isCompleted: Bool

    private enum Key: String, CodingKey { case positionMs, durationMs, isEnded, isCompleted }

    /// The server wants every field, so an unknown length is written as null.
    func encode(to encoder: any Encoder) throws {
        var container = encoder.container(keyedBy: Key.self)
        try container.encode(positionMs, forKey: .positionMs)
        try container.encode(durationMs, forKey: .durationMs)
        try container.encode(isEnded, forKey: .isEnded)
        try container.encode(isCompleted, forKey: .isCompleted)
    }
}

struct PlaybackTrack: Sendable, Equatable, Identifiable {
    var key: String
    /// Two letters where the server knows the language.
    var language: String?
    var title: String?
    var isForced = false
    var isSelected = false
    var isSecond = false
    /// The remembered timing of a subtitle: a cue at track time t is due at video time t / tempo + offset.
    var offsetMs: Int64 = 0
    var tempo = 1.0
    /// Of a sound track, where the server knows them.
    var channels: Int?

    var id: String { key }

    /// Where the track is at a place of the video.
    func time(atVideoMs position: Int64) -> Int64 { max(0, Int64(Double(position - offsetMs) * tempo)) }
}

struct PlaybackTracks: Sendable, Equatable {
    var audio: [PlaybackTrack] = []
    var subtitles: [PlaybackTrack] = []
}

struct PlaybackMarker: Sendable, Equatable {
    enum Kind: Int, Sendable { case intro = 1, credits, recap, preview }

    var kind: Kind
    var startMs: Int64
    var endMs: Int64
}

struct PlaybackChapter: Sendable, Equatable {
    var startMs: Int64
    var name: String?
}

enum SkipMode: Int, Sendable { case off = 1, button, automatic }

/// The sheets of small pictures shown while scrubbing.
struct Trickplay: Sendable, Equatable {
    var intervalSeconds: Int
    var frames: Int
    var columns: Int
    var rows: Int
    var tileWidth: Int
    var tileHeight: Int

    struct Tile: Sendable, Equatable {
        /// Sheets are counted from 1.
        var sheet: Int
        var x: Int
        var y: Int
    }

    func tile(atMs position: Int64) -> Tile? {
        let perSheet = columns * rows
        guard intervalSeconds > 0, frames > 0, perSheet > 0 else { return nil }
        let frame = min(max(0, Int(position / 1000) / intervalSeconds), frames - 1)
        let place = frame % perSheet
        return Tile(sheet: frame / perSheet + 1, x: place % columns * tileWidth, y: place / columns * tileHeight)
    }
}

enum PlaybackPreview: Sendable, Equatable {
    case none
    case sheets(Trickplay)
    /// The demo has no sheets and shows the title's picture.
    case titlePicture
}
