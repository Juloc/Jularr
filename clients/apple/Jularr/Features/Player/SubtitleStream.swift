import Foundation
import Observation

/// The text of the chosen subtitle track, loaded part by part while the server is still reading it.
@MainActor @Observable
final class SubtitleStream {
    private(set) var cues: [SubtitleCue] = []
    /// Observed, so a changed timing shows at once.
    private var track: PlaybackTrack?
    @ObservationIgnored private var asset: Int64 = 0
    @ObservationIgnored private var source: (any PlaybackSource)?
    @ObservationIgnored private var window: SubtitleWindow?
    @ObservationIgnored private var failedAt: Date?
    @ObservationIgnored private var task: Task<Void, Never>?
    @ObservationIgnored private var loading = false

    /// Nil shows none.
    func show(_ track: PlaybackTrack?, of asset: Int64, from source: any PlaybackSource, atMs position: Int64) {
        task?.cancel()
        (self.track, self.asset, self.source) = (track, asset, source)
        (cues, window, failedAt, loading) = ([], nil, nil, false)
        load(atMs: position)
    }

    func follow(atMs position: Int64) {
        guard track != nil, !loading else { return }
        if let failedAt {
            if Date.now.timeIntervalSince(failedAt) > 10 { load(atMs: position) }
        } else if let window, window.needsReload(atMs: trackTime(position)) {
            load(atMs: position)
        }
    }

    func text(atMs position: Int64) -> String? { WebVTT.text(in: cues, atMs: trackTime(position)) }

    /// The viewer shifted the track; its lines stay.
    func retime(offsetMs: Int64, tempo: Double) {
        track?.offsetMs = offsetMs
        track?.tempo = tempo
    }

    private func trackTime(_ position: Int64) -> Int64 { track?.time(atVideoMs: position) ?? position }

    private func load(atMs position: Int64) {
        guard let track, let source else { return }
        let asset = asset
        let time = trackTime(position)
        loading = true
        failedAt = nil
        task = Task {
            do {
                let answer = try await source.subtitle(asset, key: track.key, atMs: time)
                if Task.isCancelled { return }
                cues = WebVTT.parse(answer.vtt)
                window = answer.untilMs.map { SubtitleWindow(askedAtMs: time, untilMs: $0) }
            } catch {
                if Task.isCancelled { return }
                failedAt = .now
            }
            loading = false
        }
    }
}
