/// The server's audio sync: video time v plays the file's audio time (v - offset) * tempo.
struct AudioSync: Sendable, Equatable {
    var offsetMs = 0
    var tempo = 1.0

    static let stepMs = 50
    static let maximumMs = 10_000

    static let palToFilm = 0.95904
    static let filmToPal = 1.04271
    static let fps24ToPal = 1.04167
    static let palToFps24 = 0.96
    /// The TV app's tempo presets.
    static let presets = [1.0, palToFilm, filmToPal, fps24ToPal, palToFps24]

    var isNeutral: Bool { offsetMs == 0 && tempo == 1 }

    /// `direction` is 1 for later, -1 for earlier.
    func shifted(_ direction: Int) -> AudioSync {
        let offset = min(max(offsetMs + direction * AudioSync.stepMs, -AudioSync.maximumMs), AudioSync.maximumMs)
        return AudioSync(offsetMs: offset, tempo: tempo)
    }
}

/// A place where the viewer moved the sound until it fitted.
struct SyncPoint: Sendable, Equatable {
    var videoMs: Int64
    var sync: AudioSync
}

/// Two places give shift and tempo for the whole video, as on the Android phone.
enum TwoPointSync: Equatable, Sendable {
    case matched(AudioSync)
    case tooClose
    case doesNotFit

    static let minimumDistanceMs: Int64 = 60_000
    static let tempoRange = 0.90...1.10

    /// Each point says which audio time belongs to its video time: (v - offset) * tempo. The line through both gives the
    /// tempo and shift that hold everywhere.
    static func of(_ first: SyncPoint, _ second: SyncPoint) -> TwoPointSync {
        let distance = second.videoMs - first.videoMs
        guard abs(distance) >= minimumDistanceMs else { return .tooClose }
        let firstAudio = Double(first.videoMs - Int64(first.sync.offsetMs)) * first.sync.tempo
        let secondAudio = Double(second.videoMs - Int64(second.sync.offsetMs)) * second.sync.tempo
        let tempo = ((secondAudio - firstAudio) / Double(distance) * 1_000_000).rounded() / 1_000_000
        guard tempoRange.contains(tempo) else { return .doesNotFit }
        let offset = Int((Double(first.videoMs) - firstAudio / tempo).rounded())
        guard abs(offset) <= AudioSync.maximumMs else { return .doesNotFit }
        return .matched(AudioSync(offsetMs: offset, tempo: tempo))
    }
}

enum SubtitleShift {
    static let stepMs: Int64 = 100
    static let maximumMs: Int64 = 600_000

    static func moved(_ offsetMs: Int64, _ direction: Int) -> Int64 {
        min(max(offsetMs + Int64(direction) * stepMs, -maximumMs), maximumMs)
    }
}

/// "+150 ms", with a real minus.
enum ShiftText {
    static func milliseconds(_ value: Int64) -> String {
        "\(value > 0 ? "+" : value < 0 ? "\u{2212}" : "")\(abs(value)) ms"
    }
}

/// A second subtitle exists only beside a first one and is another track.
enum SecondSubtitle {
    static func offered(_ tracks: [PlaybackTrack], first: String?) -> [PlaybackTrack] {
        first == nil ? [] : tracks.filter { $0.key != first }
    }

    static func kept(_ key: String?, first: String?) -> String? {
        first == nil || key == first ? nil : key
    }
}
