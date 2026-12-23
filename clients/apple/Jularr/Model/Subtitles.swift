import Foundation

struct SubtitleCue: Sendable, Equatable {
    var startMs: Int64
    var endMs: Int64
    var text: String
}

/// WebVTT as far as plain lines need it; positions and styles are ignored.
enum WebVTT {
    static func parse(_ file: String) -> [SubtitleCue] {
        let lines = file.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
            .split(separator: "\n", omittingEmptySubsequences: false)
        var cues: [SubtitleCue] = []
        var index = 0
        while index < lines.count {
            let times = lines[index].components(separatedBy: "-->")
            index += 1
            guard times.count == 2, let start = milliseconds(times[0]), let end = milliseconds(times[1]) else { continue }
            var text: [String] = []
            while index < lines.count, !lines[index].trimmingCharacters(in: .whitespaces).isEmpty {
                let line = plain(String(lines[index]))
                if !line.isEmpty { text.append(line) }
                index += 1
            }
            if !text.isEmpty { cues.append(SubtitleCue(startMs: start, endMs: end, text: text.joined(separator: "\n"))) }
        }
        // By start; cues that start together keep the file's order.
        return cues.enumerated().sorted { ($0.element.startMs, $0.offset) < ($1.element.startMs, $1.offset) }.map(\.element)
    }

    /// Cues may overlap; all that run are shown, the earlier one first.
    static func text(in cues: [SubtitleCue], atMs position: Int64) -> String? {
        let now = cues.filter { $0.startMs <= position && position < $0.endMs }
        return now.isEmpty ? nil : now.map(\.text).joined(separator: "\n")
    }

    /// "01:02:03.400" or "02:03.400"; what follows the time, such as a position, is left out.
    private static func milliseconds(_ text: String) -> Int64? {
        guard let time = text.split(whereSeparator: \.isWhitespace).first else { return nil }
        let parts = time.split(separator: ":")
        guard parts.count == 2 || parts.count == 3,
              let seconds = Double(parts[parts.count - 1].replacingOccurrences(of: ",", with: ".")),
              let minutes = Int64(parts[parts.count - 2]),
              let hours = parts.count == 3 ? Int64(parts[0]) : 0 else { return nil }
        return (hours * 60 + minutes) * 60_000 + Int64((seconds * 1000).rounded())
    }

    private static func plain(_ line: String) -> String {
        var result = line.replacingOccurrences(of: "<[^>]*>", with: "", options: .regularExpression)
        let entities = [("&lt;", "<"), ("&gt;", ">"), ("&nbsp;", " "), ("&lrm;", ""), ("&rlm;", ""), ("&amp;", "&")]
        for (entity, character) in entities {
            result = result.replacingOccurrences(of: entity, with: character)
        }
        return result.trimmingCharacters(in: .whitespaces)
    }
}

/// A part of a track the server read ahead of the whole; times are those of the track.
struct SubtitleWindow: Sendable, Equatable {
    var fromMs: Int64
    var untilMs: Int64

    /// The server's window starts half a minute before the minute that was asked for.
    init(askedAtMs position: Int64, untilMs: Int64) {
        let minute = max(0, position) / 60_000 * 60_000
        fromMs = minute > 0 ? minute - 30_000 : 0
        self.untilMs = untilMs
    }

    func needsReload(atMs position: Int64) -> Bool { position < fromMs || position > untilMs - 20_000 }
}
