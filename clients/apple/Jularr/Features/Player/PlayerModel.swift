import AVFoundation
import Observation

/// The engine of the player: one file at a time, its session, its extras and what the viewer chose.
/// Start, watching and the end are in PlayerModel+Session.
@MainActor @Observable
final class PlayerModel {
    enum State: Equatable {
        case loading, playing, paused, buffering
        /// The server wakes its storage.
        case waiting(attempt: Int, maximum: Int)
        case failed(String)
    }

    let player = AVPlayer()
    let title: Title
    let source: any PlaybackSource
    let subtitles = SubtitleStream()
    let sheets = PreviewSheets()

    var state = State.loading
    /// Seconds; while a seek is on its way, its target.
    var position = 0.0
    var duration = 0.0
    var wantsPlay = true
    var assetID: Int64?
    var item: PlaybackItem?
    var nextItem: PlaybackItem?
    var tracks = PlaybackTracks()
    var markers: [PlaybackMarker] = []
    var chapters: [PlaybackChapter] = []
    var preview = PlaybackPreview.none
    var preferences = PlaybackPreferences()
    var audioKey: String?
    var subtitleKey: String?
    var speed = 1.0
    var ended = false
    var cardDismissed = false
    var countdown: Double?
    /// The video is over or the viewer is signed out: the view closes.
    var isDone = false

    @ObservationIgnored let sessions: PlaybackSessions
    @ObservationIgnored let onClosed: @MainActor () async -> Void
    @ObservationIgnored let onUnauthorized: @MainActor () -> Void
    @ObservationIgnored var audioStreamIndex: Int?
    /// True once the file has played, so only then there is progress to save.
    @ObservationIgnored var hasStarted = false
    /// False while a seek is on its way, when the player's time says nothing.
    @ObservationIgnored var settled = false
    /// True once a seek of this file was sent that answers.
    @ObservationIgnored var seekSent = false
    /// Skipped without asking, once each, so the viewer can go back into it.
    @ObservationIgnored var skipped: Set<Int64> = []
    @ObservationIgnored var recovering = false
    @ObservationIgnored var closed = false
    /// Counts files and sessions; an answer for an earlier one is dropped.
    @ObservationIgnored var fileNumber = 0
    @ObservationIgnored var openNumber = 0
    @ObservationIgnored var seekNumber = 0
    @ObservationIgnored var startSecond = 0.0
    @ObservationIgnored var lastReport = ContinuousClock.now
    @ObservationIgnored var budget = PlaybackRules.RestartBudget()
    @ObservationIgnored var ticker: Task<Void, Never>?
    @ObservationIgnored var observers: [any NSObjectProtocol] = []
    @ObservationIgnored private var counted = false

    init(title: Title, assetID: Int64?, source: any PlaybackSource,
         onClosed: @escaping @MainActor () async -> Void = {}, onUnauthorized: @escaping @MainActor () -> Void = {}) {
        self.title = title
        self.assetID = assetID
        self.source = source
        self.onClosed = onClosed
        self.onUnauthorized = onUnauthorized
        sessions = PlaybackSessions(source: source)
    }

    var positionMs: Int64 { Int64(max(0, position) * 1000) }
    var durationMs: Int64? { duration > 0 ? Int64(duration * 1000) : nil }

    /// The marked part the skip button is offered for.
    var shownMarker: PlaybackMarker? {
        guard let found = PlaybackRules.marker(at: positionMs, in: markers, preferences), found.mode == .button else { return nil }
        return found.marker
    }

    var cardDue: Bool {
        (hasStarted || ended) && PlaybackRules.nextCardDue(
            hasNext: item?.next != nil, ended: ended, creditsStartMs: PlaybackRules.creditsStart(markers, preferences),
            positionMs: positionMs, dismissed: cardDismissed)
    }

    // MARK: Viewer

    func toggle() {
        if state == .paused {
            if ended { seek(to: 0) }
            wantsPlay = true
            player.play()
        } else {
            wantsPlay = false
            player.pause()
        }
    }

    func seek(to seconds: Double) {
        let target = max(0, duration > 0 ? min(seconds, duration) : seconds)
        position = target
        ended = false
        settled = false
        seekNumber += 1
        let number = seekNumber
        let time = CMTime(seconds: target, preferredTimescale: 600)
        // Never before the target, or the end of an intro would land in the intro again.
        let after = CMTime(seconds: 1, preferredTimescale: 600)
        // A file that is still opening takes a seek, but none that asks for an answer.
        guard player.currentItem?.status == .readyToPlay else {
            player.seek(to: time, toleranceBefore: .zero, toleranceAfter: after)
            return
        }
        seekSent = true
        // The answer may come on any thread.
        player.seek(to: time, toleranceBefore: .zero, toleranceAfter: after) { @Sendable [weak self] _ in
            Task { @MainActor [weak self] in
                if self?.seekNumber == number { self?.settled = true }
            }
        }
    }

    func skip(_ marker: PlaybackMarker) { seek(to: Double(marker.endMs) / 1000) }

    /// Another sound track is another session at the same place.
    func chooseAudio(_ key: String) {
        guard key != audioKey, key.hasPrefix("s"), let index = Int(key.dropFirst()) else { return }
        audioKey = key
        audioStreamIndex = index
        Task { await open(at: position > 0 ? position : nil) }
    }

    func chooseSubtitle(_ key: String?) {
        guard key != subtitleKey, let assetID else { return }
        subtitleKey = key
        subtitles.show(tracks.subtitles.first { $0.key == key }, of: assetID, from: source, atMs: positionMs)
        let source = source
        let second = tracks.subtitles.first { $0.isSecond && $0.key != key }?.key
        Task { try? await source.chooseSubtitle(assetID, key: key, second: second) }
    }

    func chooseSpeed(_ value: Double) {
        speed = value
        player.defaultRate = Float(value)
        if state == .playing { player.rate = Float(value) }
    }

    func cancelNext() {
        cardDismissed = true
        countdown = nil
        if ended { isDone = true }
    }

    func playNext() { Task { await goNext(fromCard: true) } }

    func retry() {
        budget = PlaybackRules.RestartBudget()
        wantsPlay = true
        state = .loading
        Task {
            if assetID == nil { await begin() } else { await open(at: position > 0 ? position : nil) }
        }
    }

    // MARK: Picture tests

    func countLoading() {
        guard !counted else { return }
        counted = true
        LoadCounter.shared.pending += 1
    }

    func countLoaded() {
        guard counted else { return }
        counted = false
        LoadCounter.shared.pending -= 1
    }
}
