import AVFoundation
import UIKit

/// Start, watching the player, recovery and the end.
extension PlayerModel {
    func start(pictures: ImageStore) {
        guard ticker == nil, !closed else { return }
        countLoading()
        nowPlaying.attach(self)
        if let url = title.backdropURL {
            Task { [weak self] in
                if let image = await pictures.load(url, size: CGSize(width: 640, height: 360)), self?.closed == false {
                    self?.nowPlaying.setPicture(image)
                }
            }
        }
        let audio = AVAudioSession.sharedInstance()
        try? audio.setCategory(.playback, mode: .moviePlayback)
        try? audio.setActive(true)
        let center = NotificationCenter.default
        observers = [
            center.addObserver(forName: AVPlayerItem.didPlayToEndTimeNotification, object: nil, queue: .main) { [weak self] note in
                let item = (note.object as? AVPlayerItem).map { ObjectIdentifier($0) }
                MainActor.assumeIsolated { self?.reachedEnd(item) }
            },
            center.addObserver(forName: AVPlayerItem.failedToPlayToEndTimeNotification, object: nil, queue: .main) { [weak self] note in
                let item = (note.object as? AVPlayerItem).map { ObjectIdentifier($0) }
                MainActor.assumeIsolated { self?.broke(item) }
            }
        ]
        ticker = Task { [weak self] in
            while !Task.isCancelled {
                self?.tick()
                try? await Task.sleep(for: .milliseconds(250))
            }
        }
        Task { await begin() }
    }

    /// Finds the file when none was named, loads its extras and opens a session.
    func begin() async {
        fileNumber += 1
        let number = fileNumber
        state = .loading
        do {
            let asset: Int64
            if let assetID {
                asset = assetID
            } else {
                asset = try await source.asset(for: title)
            }
            guard number == fileNumber, !closed else { return }
            assetID = asset
            Task { await loadExtras(asset, number) }
            if !title.isMovie { Task { await loadSeasons(number) } }
            await open(at: nil)
        } catch {
            if number == fileNumber, !closed { failed(error) }
        }
    }

    /// Nil starts where the server says.
    func open(at seconds: Double?) async {
        guard let asset = assetID, !closed else { return }
        openNumber += 1
        let number = openNumber
        if hasStarted { sessions.update(positionMs: positionMs, durationMs: durationMs) }
        player.pause()
        player.replaceCurrentItem(with: nil)
        settled = false
        state = .loading
        let channels = StartRequest.channels(output: AVAudioSession.sharedInstance().maximumOutputNumberOfChannels)
        do {
            let request = StartRequest(audioStreamIndex: audioStreamIndex, maxAudioChannels: channels, quality: quality.requested,
                                       audioOffsetMs: syncChoice?.offsetMs, audioTempo: syncChoice?.tempo)
            let opened = try await sessions.open(asset, request) { attempt, maximum in
                state = .waiting(attempt: attempt, maximum: maximum)
                countLoaded()
            }
            guard let opened, number == openNumber, !closed else { return }
            // Not to be remembered: the server forgets what the start just kept.
            if syncChoice != nil, !remembersSync {
                let source = source
                save { try await source.resetAudioSync(asset) }
            }
            attach(opened, at: seconds ?? Double(opened.plan.resumeMs) / 1000)
        } catch APIError.server(_, "playback_conversion_unavailable"?)
                    where number == openNumber && !closed && (syncChoice != nil || quality != .automatic) {
            // A server that cannot convert plays the file without the viewer's sound shift and quality.
            syncChoice = nil
            quality = .automatic
            await open(at: seconds)
        } catch {
            if number == openNumber, !closed { failed(error) }
        }
    }

    private func attach(_ opened: PlaybackSessions.Opened, at seconds: Double) {
        state = .loading
        if let length = opened.plan.durationMs { duration = Double(length) / 1000 }
        if let index = opened.plan.audioStreamIndex { audioKey = "s\(index)" }
        appliedSync = AudioSync(offsetMs: opened.plan.audioOffsetMs, tempo: opened.plan.audioTempo)
        sessionID = opened.plan.sessionID
        facts = nil
        startSecond = seconds
        seekSent = false
        player.replaceCurrentItem(with: AVPlayerItem(url: opened.url))
        player.defaultRate = Float(speed)
        seek(to: seconds)
        if wantsPlay { player.play() }
    }

    /// Also for a player that was opened without the series known, as from "Continue watching".
    private func loadSeasons(_ number: Int) async {
        guard let found = try? await source.seasons(of: title), number == fileNumber, !closed else { return }
        seasons = found
    }

    private func loadExtras(_ asset: Int64, _ number: Int) async {
        let source = source
        async let foundItem = try? source.item(asset)
        async let foundPreferences = try? source.preferences()
        async let foundTracks = try? source.tracks(asset)
        async let foundMarkers = try? source.markers(asset)
        async let foundChapters = try? source.chapters(asset)
        async let foundPreview = source.preview(asset)

        let newItem = await foundItem
        let newPreferences = await foundPreferences
        guard number == fileNumber, !closed else { return }
        item = newItem
        if let newPreferences {
            preferences = newPreferences
            applySpeed(newPreferences.speed)
        }
        let newTracks = await foundTracks
        let newMarkers = await foundMarkers
        let newChapters = await foundChapters
        let newPreview = await foundPreview
        guard number == fileNumber, !closed else { return }
        tracks = newTracks ?? PlaybackTracks()
        markers = newMarkers ?? []
        chapters = newChapters ?? []
        preview = newPreview
        if audioKey == nil { audioKey = tracks.audio.first(where: \.isSelected)?.key }
        if let chosen = tracks.subtitles.first(where: \.isSelected) {
            subtitleKey = chosen.key
            subtitles.show(chosen, of: asset, from: source, atMs: positionMs)
            secondSubtitleKey = SecondSubtitle.kept(tracks.subtitles.first(where: \.isSecond)?.key, first: chosen.key)
            showSecond(of: asset)
        }
        if let next = newItem?.next {
            let following = try? await source.item(next)
            if number == fileNumber { nextItem = following }
        }
    }

    private func tick() {
        if case .failed = state { return }
        guard !closed, let current = player.currentItem else { return }
        if current.status == .failed {
            Task { await recover() }
            return
        }
        guard current.status == .readyToPlay else { return }
        // The place asked for while the file was opening; most often the player is there already.
        if !settled, !seekSent {
            if abs(player.currentTime().seconds - position) < 2 { settled = true } else { seek(to: position) }
        }
        if duration <= 0 {
            let total = current.duration.seconds
            if total.isFinite, total > 0 { duration = total }
        }
        if settled, !ended {
            let time = player.currentTime().seconds
            if time.isFinite { position = time }
        }
        let before = state
        switch player.timeControlStatus {
        case .playing:
            state = .playing
            wantsPlay = true
            if settled, !hasStarted {
                hasStarted = true
                lastReport = .now
            }
            if position > startSecond + 0.5 { countLoaded() }
        case .waitingToPlayAtSpecifiedRate:
            state = hasStarted ? .buffering : .loading
        default:
            // Paused by the system, too: a call, pulled headphones, the small window.
            if settled, hasStarted || !wantsPlay {
                state = .paused
                wantsPlay = false
            }
        }
        UIApplication.shared.isIdleTimerDisabled = state == .playing
        if before == .playing, state == .paused { report() }
        if hasStarted, ContinuousClock.now - lastReport >= PlaybackRules.reportEvery { report() }
        subtitles.follow(atMs: positionMs)
        secondSubtitles.follow(atMs: positionMs)
        publishNowPlaying()
        if state == .playing, settled,
           let found = PlaybackRules.marker(at: positionMs, in: markers, preferences), found.mode == .automatic,
           skipped.insert(found.marker.startMs).inserted {
            skip(found.marker)
        }
        countDown()
    }

    private func countDown() {
        if !ended, let credits = PlaybackRules.creditsStart(markers, preferences), positionMs < credits { cardDismissed = false }
        guard cardDue, preferences.autoplayNext, !cardDismissed else {
            countdown = nil
            return
        }
        guard state == .playing || ended else { return }
        let left = (countdown ?? PlaybackRules.autoplaySeconds) - 0.25
        countdown = left
        if left <= 0 {
            countdown = nil
            playNext()
        }
    }

    func report() {
        guard hasStarted, !closed else { return }
        lastReport = .now
        sessions.update(positionMs: positionMs, durationMs: durationMs)
        Task {
            if await sessions.report() == .lost { await recover(lost: true) }
        }
    }

    /// The app goes to the background: the request still gets out.
    func leave() {
        guard hasStarted, !closed else { return }
        sessions.update(positionMs: positionMs, durationMs: durationMs)
        let background = UIApplication.shared.beginBackgroundTask()
        Task {
            _ = await sessions.report()
            UIApplication.shared.endBackgroundTask(background)
        }
    }

    private func reachedEnd(_ finished: ObjectIdentifier?) {
        guard !closed, finished == player.currentItem.map({ ObjectIdentifier($0) }) else { return }
        ended = true
        wantsPlay = false
        state = .paused
        position = duration
        report()
        if item?.next == nil { isDone = true }
    }

    private func broke(_ broken: ObjectIdentifier?) {
        guard broken == player.currentItem.map({ ObjectIdentifier($0) }) else { return }
        Task { await recover() }
    }

    /// A failed file is converted once; a lost session is started again at the same place.
    private func recover(lost known: Bool = false) async {
        guard !closed, !recovering, let asset = assetID else { return }
        recovering = true
        defer { recovering = false }
        let number = openNumber
        let error = player.currentItem?.error as NSError?
        let logged = player.currentItem?.errorLog()?.events ?? []
        var lost = known || logged.contains(where: { [404, 410].contains($0.errorStatusCode) })
        if !lost { lost = await sessions.report() == .lost }
        guard number == openNumber, !closed else { return }
        let step = PlaybackRules.afterFailure(lost: lost, network: error?.domain == NSURLErrorDomain,
                                              converted: sessions.isConverted(asset), budget: &budget, at: .now)
        switch step {
        case .convert:
            sessions.convert(asset)
            await open(at: position > 0 ? position : nil)
        case .restart:
            await open(at: position > 0 ? position : nil)
        case .fail:
            openNumber += 1
            player.pause()
            player.replaceCurrentItem(with: nil)
            await sessions.end()
            guard !closed else { return }
            state = .failed(Texts.playbackFailed)
            countLoaded()
        }
    }

    func failed(_ error: any Error) {
        if error is CancellationError { return }
        countLoaded()
        if error as? APIError == .unauthorized {
            onUnauthorized()
            isDone = true
            return
        }
        state = .failed(Texts.playbackError(error as? APIError ?? .invalidResponse))
    }

    func goNext(fromCard: Bool) async {
        guard let next = item?.next else { return }
        await switchTo(next, completed: PlaybackRules.isCompleted(ended: ended, nextFromCard: fromCard))
    }

    /// Ends this file's session and starts another file in the same player.
    func switchTo(_ next: Int64, completed: Bool) async {
        guard !closed else { return }
        restart?.cancel()
        flushShifts()
        // Cleared first, so the card cannot ask a second time.
        item = nil
        countdown = nil
        fileNumber += 1
        openNumber += 1
        if hasStarted { sessions.update(positionMs: positionMs, durationMs: durationMs) }
        hasStarted = false
        player.pause()
        player.replaceCurrentItem(with: nil)
        state = .loading
        await sessions.close(completed: completed)
        guard !closed else { return }
        (assetID, nextItem, audioKey, audioStreamIndex, subtitleKey) = (next, nil, nil, nil, nil)
        (tracks, markers, chapters, preview) = (PlaybackTracks(), [], [], .none)
        (secondSubtitleKey, syncChoice, appliedSync, sessionID, facts) = (nil, nil, AudioSync(), nil, nil)
        restartSyncPoints()
        remembersSync = true
        (position, duration, ended, cardDismissed, wantsPlay) = (0, 0, false, false, true)
        budget = PlaybackRules.RestartBudget()
        skipped = []
        subtitles.show(nil, of: next, from: source, atMs: 0)
        secondSubtitles.show(nil, of: next, from: source, atMs: 0)
        sheets.reset()
        await begin()
    }

    func close() {
        guard !closed else { return }
        closed = true
        if hasStarted { sessions.update(positionMs: positionMs, durationMs: durationMs) }
        ticker?.cancel()
        restart?.cancel()
        flushShifts()
        nowPlaying.detach()
        observers.forEach { NotificationCenter.default.removeObserver($0) }
        observers = []
        player.pause()
        player.replaceCurrentItem(with: nil)
        subtitles.show(nil, of: 0, from: source, atMs: 0)
        secondSubtitles.show(nil, of: 0, from: source, atMs: 0)
        UIApplication.shared.isIdleTimerDisabled = false
        countLoaded()
        try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        let completed = PlaybackRules.isCompleted(ended: ended, nextFromCard: false)
        Task {
            await sessions.close(completed: completed)
            await onClosed()
        }
    }
}
