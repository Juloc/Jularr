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
    let secondSubtitles = SubtitleStream()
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
    /// A series' episodes; empty for a film and until they are there.
    var seasons: [Season] = []
    var preview = PlaybackPreview.none
    var preferences = PlaybackPreferences()
    var audioKey: String?
    var subtitleKey: String?
    var speed = 1.0
    var secondSubtitleKey: String?
    var quality = PictureQuality.automatic
    var format: VideoFormat = VideoFormat.stored(in: .standard) {
        didSet { format.store(in: .standard) }
    }
    var subtitleStyle: SubtitleStyle = SubtitleStyle.stored(in: .standard) {
        didSet { subtitleStyle.store(in: .standard) }
    }
    /// What the viewer set for this file's sound; nil leaves it to the server.
    var syncChoice: AudioSync?
    /// What the running session applies.
    var appliedSync = AudioSync()
    /// The server keeps the sound's fit for this file.
    var remembersSync = true
    /// The first of the two places the sound is fitted at, and why the second did not work.
    var firstSyncPoint: SyncPoint?
    var syncProblem: TwoPointSync?
    var sessionID: String?
    var facts: PlaybackFacts?
    /// Held down: twice as fast until let go.
    var isHolding = false
    var ended = false
    var cardDismissed = false
    var countdown: Double?
    /// The video is over or the viewer is signed out: the view closes.
    var isDone = false

    @ObservationIgnored let sessions: PlaybackSessions
    @ObservationIgnored let nowPlaying = NowPlaying()
    /// The restart that waits for the last touch.
    @ObservationIgnored var restart: Task<Void, Never>?
    /// The last save on its way; the next one waits for it.
    @ObservationIgnored var saving: Task<Void, Never>?
    /// Subtitle tracks whose timing is not saved yet.
    @ObservationIgnored var shiftedKeys: Set<String> = []
    @ObservationIgnored var shiftSave: Task<Void, Never>?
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

    /// The episode that plays, else where the viewer stopped, else the year.
    var line: String {
        if let item, let season = item.season, let episode = item.episode {
            return Texts.episodeLine(item, season: season, episode: episode)
        }
        if let label = title.resume?.label, !label.isEmpty { return label }
        return title.year.map { String($0) } ?? ""
    }

    // MARK: Viewer

    func toggle() {
        if state == .paused { play() } else { pause() }
    }

    func play() {
        if ended { seek(to: 0) }
        wantsPlay = true
        player.play()
    }

    func pause() {
        wantsPlay = false
        player.pause()
    }

    func holdFast(_ hold: Bool) {
        guard hold != isHolding, !hold || state == .playing else { return }
        isHolding = hold
        if hold {
            player.rate = 2
        } else if state == .playing || state == .buffering {
            player.rate = Float(speed)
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

    func cancelNext() {
        cardDismissed = true
        countdown = nil
        if ended { isDone = true }
    }

    func playNext() { Task { await goNext(fromCard: true) } }

    /// Another episode from the list, in the same player.
    func playEpisode(_ asset: Int64) {
        guard asset != assetID else { return }
        let completed = PlaybackRules.isCompleted(ended: ended, nextFromCard: false)
        Task { await switchTo(asset, completed: completed) }
    }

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
