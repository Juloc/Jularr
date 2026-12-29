import AVFoundation

/// What the viewer adjusts, and what of it the server keeps.
extension PlayerModel {
    var shownSync: AudioSync { syncChoice ?? appliedSync }

    // MARK: Picture and speed

    /// Another quality is another session at the same place.
    func chooseQuality(_ value: PictureQuality) {
        guard value != quality else { return }
        quality = value
        restart?.cancel()
        Task { await open(at: position > 0 ? position : nil) }
    }

    func applySpeed(_ value: Double) {
        guard value > 0 else { return }
        speed = value
        player.defaultRate = Float(value)
        if state == .playing, !isHolding { player.rate = Float(value) }
    }

    func chooseSpeed(_ value: Double) {
        guard value != speed else { return }
        applySpeed(value)
        preferences.speed = value
        let source = source
        save { try await source.saveSpeed(value) }
    }

    /// Changes one choice and sends the others back as the server has them now.
    func changePreferences(_ edit: @escaping @Sendable (inout PlaybackPreferences) -> Void) {
        edit(&preferences)
        let source = source
        save {
            var stored = try await source.preferences()
            edit(&stored)
            try await source.savePreferences(stored)
        }
    }

    /// One save after the other, so an earlier one cannot overwrite a later one.
    func save(_ work: @escaping @Sendable () async throws -> Void) {
        let previous = saving
        saving = Task {
            await previous?.value
            try? await work()
        }
    }

    // MARK: Sound

    func chooseSync(_ sync: AudioSync) {
        guard sync != shownSync else { return }
        syncChoice = sync
        restart?.cancel()
        restart = Task { [weak self] in
            do { try await Task.sleep(for: PlaybackRules.settleDelay) } catch { return }
            // On its own, so a later touch cannot cancel a session that is being opened.
            Task { [weak self] in await self?.applySync() }
        }
    }

    private func applySync() async {
        guard let asset = assetID, !closed else { return }
        // The server does not remember "no shift", so what it has is forgotten.
        if syncChoice?.isNeutral == true { try? await source.resetAudioSync(asset) }
        await open(at: position > 0 ? position : nil)
    }

    func markSync() {
        firstSyncPoint = SyncPoint(videoMs: positionMs, sync: shownSync)
        syncProblem = nil
    }

    func matchSync() {
        guard let first = firstSyncPoint else { return }
        let result = TwoPointSync.of(first, SyncPoint(videoMs: positionMs, sync: shownSync))
        if case .matched(let sync) = result {
            restartSyncPoints()
            chooseSync(sync)
        } else {
            syncProblem = result
        }
    }

    func restartSyncPoints() {
        firstSyncPoint = nil
        syncProblem = nil
    }

    func rememberSync(_ on: Bool) {
        guard on != remembersSync, let asset = assetID else { return }
        remembersSync = on
        if !on {
            let source = source
            save { try await source.resetAudioSync(asset) }
        } else if syncChoice?.isNeutral == false {
            // A new session with the choice makes the server keep it.
            restart?.cancel()
            Task { await open(at: position > 0 ? position : nil) }
        }
    }

    func resetSync() {
        guard let asset = assetID else { return }
        restart?.cancel()
        restartSyncPoints()
        syncChoice = nil
        appliedSync = AudioSync()
        Task {
            try? await source.resetAudioSync(asset)
            await open(at: position > 0 ? position : nil)
        }
    }

    // MARK: Subtitles

    func chooseSubtitle(_ key: String?) {
        guard key != subtitleKey, let assetID else { return }
        subtitleKey = key
        subtitles.show(tracks.subtitles.first { $0.key == key }, of: assetID, from: source, atMs: positionMs)
        secondSubtitleKey = SecondSubtitle.kept(secondSubtitleKey, first: key)
        showSecond(of: assetID)
        saveChoice(of: assetID)
    }

    func chooseSecondSubtitle(_ key: String?) {
        guard key != secondSubtitleKey, let assetID else { return }
        secondSubtitleKey = SecondSubtitle.kept(key, first: subtitleKey)
        showSecond(of: assetID)
        saveChoice(of: assetID)
    }

    func showSecond(of asset: Int64) {
        let track = tracks.subtitles.first { $0.key == secondSubtitleKey }
        secondSubtitles.show(track, of: asset, from: source, atMs: positionMs)
    }

    private func saveChoice(of asset: Int64) {
        let source = source
        let key = subtitleKey
        let second = secondSubtitleKey
        save { try await source.chooseSubtitle(asset, key: key, second: second) }
    }

    /// Moves a track at once; it is saved when the touches stop.
    func shiftSubtitle(_ key: String, _ direction: Int) {
        guard let index = tracks.subtitles.firstIndex(where: { $0.key == key }) else { return }
        tracks.subtitles[index].offsetMs = SubtitleShift.moved(tracks.subtitles[index].offsetMs, direction)
        retime(tracks.subtitles[index])
        shiftedKeys.insert(key)
        shiftSave?.cancel()
        shiftSave = Task { [weak self] in
            do { try await Task.sleep(for: PlaybackRules.settleDelay) } catch { return }
            self?.flushShifts()
        }
    }

    func flushShifts() {
        shiftSave?.cancel()
        guard let asset = assetID else { return }
        let source = source
        for track in tracks.subtitles where shiftedKeys.contains(track.key) {
            save { try await source.saveSubtitleSync(asset, key: track.key, offsetMs: track.offsetMs, tempo: track.tempo) }
        }
        shiftedKeys = []
    }

    func resetSubtitleShift(_ key: String) {
        guard let asset = assetID, let index = tracks.subtitles.firstIndex(where: { $0.key == key }) else { return }
        tracks.subtitles[index].offsetMs = 0
        tracks.subtitles[index].tempo = 1
        retime(tracks.subtitles[index])
        shiftedKeys.remove(key)
        let source = source
        save { try await source.resetSubtitleSync(asset, key: key) }
    }

    private func retime(_ track: PlaybackTrack) {
        if track.key == subtitleKey { subtitles.retime(offsetMs: track.offsetMs, tempo: track.tempo) }
        if track.key == secondSubtitleKey { secondSubtitles.retime(offsetMs: track.offsetMs, tempo: track.tempo) }
    }

    // MARK: Facts and lock screen

    func loadFacts() async {
        guard let session = sessionID else { return }
        let found = try? await source.facts(session)
        if session == sessionID { facts = found }
    }

    func publishNowPlaying() {
        nowPlaying.show(NowPlayingState(title: title.name, line: line, duration: duration, position: position,
                                        rate: state == .playing ? Double(player.rate) : 0, hasNext: item?.next != nil))
    }
}
