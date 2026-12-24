import Foundation

/// Playback on the account's server.
struct ServerPlayback: PlaybackSource {
    let client: APIClient

    var memoryKey: String { client.origin.string }

    private static let videoAsset = 1, audioTrack = 2, subtitleTrack = 3, directMode = 1

    func asset(for title: Title) async throws -> Int64 {
        guard let work = Int64(title.id), work > 0 else { throw APIError.invalidResponse }
        let continued = try await client.get([DTO.Continue].self, "/api/v1/continue")
            .first { $0.workId == work && $0.mediaAssetTypeId == Self.videoAsset }
        if let continued { return continued.mediaAssetId }
        if title.isMovie {
            let page = try await client.get(DTO.Page<DTO.Version>.self, "/api/v1/works/\(work)/availability?page=1&pageSize=100")
            let file = page.items.first { $0.isAvailable && $0.fileCount > 0 && $0.mediaAssetTypeId == Self.videoAsset }
            guard let id = file?.id else { throw APIError.notFound }
            return id
        }
        guard let id = DetailsData(seasons: try await seasons(of: title)).nextEpisode?.assetID else { throw APIError.notFound }
        return id
    }

    func seasons(of title: Title) async throws -> [Season] {
        guard let work = Int64(title.id), work > 0 else { throw APIError.invalidResponse }
        let mapping = ServerMapping(origin: client.origin)
        var seasons: [Season] = []
        for season in try await client.get([DTO.Season].self, "/api/v1/works/\(work)/seasons") {
            let episodes = try await client.get([DTO.Episode].self, "/api/v1/works/\(work)/seasons/\(season.seasonNumber)/episodes")
            if !episodes.isEmpty {
                seasons.append(Season(number: season.seasonNumber, episodes: episodes.map { mapping.episode($0) }))
            }
        }
        return seasons
    }

    func item(_ asset: Int64) async throws -> PlaybackItem {
        let item = try await client.get(DTO.PlaybackItem.self, "/api/v1/playback/assets/\(asset)")
        return PlaybackItem(assetID: item.mediaAssetId, season: item.parentUnitNumber, episode: item.unitNumber,
                            unitTitle: item.unitTitle.flatMap { $0.isEmpty ? nil : $0 }, next: item.nextMediaAssetId)
    }

    func start(_ asset: Int64, _ request: StartRequest) async throws -> PlaybackPlan {
        let answer = try await send("/api/v1/playback/assets/\(asset)/sessions", method: "POST", request)
        let plan = try client.decode(DTO.PlaybackPlan.self, from: answer)
        guard UUID(uuidString: plan.playbackSessionId) != nil else { throw APIError.invalidResponse }
        return PlaybackPlan(sessionID: plan.playbackSessionId, isDirect: plan.playbackModeTypeId == Self.directMode,
                            resumeMs: max(0, plan.resumePositionMs), durationMs: plan.durationMs.flatMap { $0 > 0 ? $0 : nil },
                            audioStreamIndex: plan.audioStreamIndex, audioOffsetMs: plan.audioOffsetMs ?? 0,
                            audioTempo: plan.audioTempo ?? 1)
    }

    /// The signed address the server makes for players that send no header. An older server makes none for a
    /// file as it is and answers "not found".
    func address(of plan: PlaybackPlan) async throws -> URL {
        let answer = try await client.get(DTO.Address.self, "/api/v1/playback/sessions/\(plan.sessionID)/cast")
        guard let base = URL(string: client.origin.string + "/"), let url = URL(string: answer.url, relativeTo: base)?.absoluteURL,
              client.origin.matches(url) else { throw APIError.invalidResponse }
        return url
    }

    func report(_ session: String, _ progress: PlaybackProgress) async throws {
        let answer = try await send("/api/v1/playback/sessions/\(session)", method: "PUT", progress)
        try confirm(answer)
    }

    func tracks(_ asset: Int64) async throws -> PlaybackTracks {
        let tracks = try await client.get([DTO.Track].self, "/api/v1/playback/assets/\(asset)/tracks")
        // Picture subtitles have no text to draw.
        let offered = tracks.filter { $0.isSupported && $0.isPicture != true }
        func list(_ type: Int) -> [PlaybackTrack] {
            offered.filter { $0.mediaTrackTypeId == type }.map { track in
                PlaybackTrack(key: track.key, language: Language.tags([track.languageCode ?? track.language].compactMap { $0 }).first,
                              title: track.title.flatMap { $0.isEmpty ? nil : $0 }, isForced: track.isForced ?? false,
                              isSelected: track.isSelected ?? false, isSecond: track.isSecond ?? false,
                              offsetMs: track.offsetMs ?? 0, tempo: track.tempo.flatMap { $0 > 0 ? $0 : nil } ?? 1,
                              channels: track.channels.flatMap { $0 > 0 ? $0 : nil })
            }
        }
        return PlaybackTracks(audio: list(Self.audioTrack), subtitles: list(Self.subtitleTrack))
    }

    func markers(_ asset: Int64) async throws -> [PlaybackMarker] {
        try await client.get([DTO.Marker].self, "/api/v1/playback/assets/\(asset)/markers").compactMap { marker in
            PlaybackMarker.Kind(rawValue: marker.mediaMarkerKindTypeId).map {
                PlaybackMarker(kind: $0, startMs: marker.startMs, endMs: marker.endMs)
            }
        }
    }

    func chapters(_ asset: Int64) async throws -> [PlaybackChapter] {
        try await client.get([DTO.Chapter].self, "/api/v1/playback/assets/\(asset)/chapters")
            .map { PlaybackChapter(startMs: $0.startMs, name: PlaybackRules.ownChapterName($0.title)) }
    }

    func preview(_ asset: Int64) async -> PlaybackPreview {
        guard let info = try? await client.get(DTO.Trickplay.self, "/api/v1/playback/assets/\(asset)/trickplay") else { return .none }
        return .sheets(Trickplay(intervalSeconds: info.intervalSeconds, frames: info.frames, columns: info.columns, rows: info.rows,
                                 tileWidth: info.tileWidth, tileHeight: info.tileHeight))
    }

    func sheet(_ asset: Int64, _ number: Int) async throws -> Data {
        try await client.send("/api/v1/playback/assets/\(asset)/trickplay/\(number)", accept: "image/jpeg").data
    }

    func subtitle(_ asset: Int64, key: String, atMs position: Int64) async throws -> SubtitleText {
        let answer = try await client.send("/api/v1/playback/assets/\(asset)/subtitles/\(encoded(key))?positionMs=\(max(0, position))",
                                           accept: "text/vtt")
        return SubtitleText(vtt: String(decoding: answer.data, as: UTF8.self),
                            untilMs: answer.response.value(forHTTPHeaderField: "Jularr-Subtitle-Until").flatMap { Int64($0) })
    }

    /// Both fields are required by the server, so "off" is written as null.
    private struct SubtitleChoice: Encodable {
        let key: String?
        let secondKey: String?

        private enum Field: String, CodingKey { case key, secondKey }

        func encode(to encoder: any Encoder) throws {
            var container = encoder.container(keyedBy: Field.self)
            try container.encode(key, forKey: .key)
            try container.encode(secondKey, forKey: .secondKey)
        }
    }

    func chooseSubtitle(_ asset: Int64, key: String?, second: String?) async throws {
        let answer = try await send("/api/v1/playback/assets/\(asset)/subtitle-choice", method: "PUT",
                                    SubtitleChoice(key: key, secondKey: key == nil ? nil : second))
        try confirm(answer)
    }

    func preferences() async throws -> PlaybackPreferences {
        try await client.get(PlaybackPreferences.self, "/api/v1/playback/preferences")
    }

    func savePreferences(_ preferences: PlaybackPreferences) async throws {
        try confirm(try await send("/api/v1/playback/preferences", method: "PUT", preferences))
    }

    func saveSpeed(_ speed: Double) async throws {
        try confirm(try await send("/api/v1/playback/preferences/speed", method: "PUT", ["speed": speed]))
    }

    func facts(_ session: String) async throws -> PlaybackFacts {
        try await client.get(PlaybackFacts.self, "/api/v1/playback/sessions/\(session)/facts")
    }

    func resetAudioSync(_ asset: Int64) async throws {
        try confirm(try await client.send("/api/v1/playback/assets/\(asset)/audio-sync", method: "DELETE").data)
    }

    private struct SubtitleTiming: Encodable {
        let offsetMs: Int64
        let tempo: Double
    }

    func saveSubtitleSync(_ asset: Int64, key: String, offsetMs: Int64, tempo: Double) async throws {
        try confirm(try await send("/api/v1/playback/assets/\(asset)/subtitles/\(encoded(key))/sync", method: "PUT",
                                   SubtitleTiming(offsetMs: offsetMs, tempo: tempo)))
    }

    func resetSubtitleSync(_ asset: Int64, key: String) async throws {
        try confirm(try await client.send("/api/v1/playback/assets/\(asset)/subtitles/\(encoded(key))/sync", method: "DELETE").data)
    }

    /// A track key as one part of a path.
    private func encoded(_ key: String) -> String {
        let plain = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-_."))
        return key.addingPercentEncoding(withAllowedCharacters: plain) ?? key
    }

    private func confirm(_ answer: Data) throws {
        if try !client.decode(DTO.Success.self, from: answer).success { throw APIError.invalidResponse }
    }

    private func send(_ path: String, method: String, _ body: some Encodable) async throws -> Data {
        try await client.send(path, method: method, body: try JSONEncoder().encode(body)).data
    }
}
