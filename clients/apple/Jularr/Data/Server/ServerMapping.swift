import Foundation

/// The server's answers as the app's own values. What is unknown stays absent.
struct ServerMapping: Sendable {
    let origin: ServerOrigin
    /// "S2 E4" from season and episode number.
    var place: @Sendable (_ season: String, _ episode: String) -> String = { "S\($0) E\($1)" }

    private static let movie = 1, series = 2, anime = 1, videoAsset = 1
    private static let mediaStateRequested = 2, mediaStateAvailable = 3
    /// Partial, partial with another language, partial with the preferred subtitles.
    private static let partialStates: Set<Int> = [2, 9, 11]

    static func isVideo(_ mediaTypeID: Int) -> Bool { mediaTypeID == movie || mediaTypeID == series }

    /// A server-relative or absolute address of a picture.
    func url(_ reference: String?) -> URL? {
        guard let reference, !reference.isEmpty, let base = URL(string: origin.string + "/") else { return nil }
        return URL(string: reference, relativeTo: base)?.absoluteURL
    }

    /// Availability 1 available, 2 partial, 4 downloading, 5 searching, 6 requested, 7 to 11 there with another language.
    static func state(availability: Int?, units: Int?) -> TitleState {
        if (units ?? 0) > 0 { return .available }
        return switch availability {
        case 1, 2, 7, 8, 9, 10, 11: .available
        case 4: .downloading(percent: nil)
        case 5: .searching
        case 6: .requested
        default: .missing
        }
    }

    /// The server's counts of available and monitored units. A partial state is never "all there", even where the
    /// counts do not show it.
    static func episodes(availability: Int?, available: Int?, monitored: Int?) -> EpisodeCount? {
        let partial = partialStates.contains(availability ?? 0)
        guard let available, let monitored, monitored > 0, !(partial && available >= monitored) else {
            return partial ? EpisodeCount(here: 0, total: 0) : nil
        }
        return EpisodeCount(here: min(available, monitored), total: monitored)
    }

    static func presence(_ item: DTO.Availability) -> WorkPresence {
        WorkPresence(episodes: episodes(availability: item.availabilityStateId, available: item.availableUnits,
                                        monitored: item.monitoredUnits),
                     watchlisted: item.isWatchlisted)
    }

    static func state(mediaState: Int?) -> TitleState {
        switch mediaState {
        case mediaStateAvailable: .available
        case mediaStateRequested: .requested
        default: .missing
        }
    }

    private func base(id: Int64, name: String, type: Int, subtype: Int?, year: Int?, rating: Double?, state: TitleState) -> Title {
        let isAnime = subtype == Self.anime
        return Title(id: String(id), name: name, year: year.flatMap { $0 > 0 ? $0 : nil }, rating: rating.flatMap { $0 > 0 ? $0 : nil },
                     kind: isAnime ? .anime : type == Self.movie ? .movie : .series, isMovie: type == Self.movie, state: state)
    }

    func card(_ card: DTO.WorkCard) -> Title? {
        guard Self.isVideo(card.mediaTypeId) else { return nil }
        var title = base(id: card.id, name: card.title, type: card.mediaTypeId, subtype: card.mediaSubtypeId, year: card.releaseYear,
                          rating: card.rating, state: Self.state(availability: card.availabilityStateId, units: card.availableUnits))
        title.posterURL = url(card.posterUrl)
        title.languages = (card.audioLanguages ?? []).map(Language.code)
        title.subtitleLanguages = card.subtitleLanguages?.map(Language.code)
        title.watchlisted = card.isWatchlisted
        if !title.isMovie {
            title.episodes = Self.episodes(availability: card.availabilityStateId, available: card.availableUnits,
                                           monitored: card.monitoredUnits)
        }
        return title
    }

    func card(_ item: DTO.Continue) -> Title? {
        guard item.mediaAssetTypeId == Self.videoAsset, Self.isVideo(item.mediaTypeId) else { return nil }
        var title = base(id: item.workId, name: item.title, type: item.mediaTypeId, subtype: item.mediaSubtypeId,
                          year: item.releaseYear, rating: nil, state: .available)
        title.posterURL = url(item.posterUrl)
        // The list names no wide picture, but the server keeps one under a fixed name.
        title.guessedBackdropURL = url("/api/v1/covers/\(item.workId)/backdrop-500")
        title.watchlisted = item.isWatchlisted
        title.resume = resume(item)
        return title
    }

    func resume(_ item: DTO.Continue) -> Resume {
        let total = item.durationMs.flatMap { $0 > 0 ? $0 : nil }
        let left = total.flatMap { $0 > item.positionMs ? Int(($0 - item.positionMs) / 1000) : nil }
        let label: String = if let season = item.parentUnitNumber, let episode = item.unitNumber {
            place("\(season)", "\(episode)")
        } else { "" }
        return Resume(label: label, secondsLeft: left, progress: total.map { Self.fraction(item.positionMs, of: $0) })
    }

    private static func fraction(_ position: Int64, of total: Int64) -> Double {
        min(1, max(0, Double(position) / Double(total)))
    }

    /// `type` comes from the scope when the title does not say anime itself.
    func card(_ item: DTO.Discover, anime: Bool = false) -> Title {
        var title = base(id: item.workId, name: item.title, type: item.mediaTypeId, subtype: anime ? Self.anime : nil,
                          year: item.releaseYear, rating: item.rating, state: Self.state(mediaState: item.mediaStateTypeId))
        title.backdropURL = url(item.backdropUrl)
        title.posterURL = url(item.posterUrl) ?? title.backdropURL
        title.overview = item.overview.flatMap { $0.isEmpty ? nil : $0 }
        return title
    }

    func card(_ item: DTO.Catalog, type: Int) -> Title {
        var title = base(id: item.workId, name: item.title, type: type, subtype: Self.anime, year: item.releaseYear,
                          rating: item.rating, state: Self.state(mediaState: item.mediaStateTypeId))
        title.posterURL = url(item.posterUrl)
        return title
    }

    /// Nil for a scope that is not video.
    func card(_ item: DTO.Suggestion) -> Title? {
        let type: Int, subtype: Int?
        switch item.scopeSlug {
        case "movies": (type, subtype) = (Self.movie, nil)
        case "series": (type, subtype) = (Self.series, nil)
        case "anime": (type, subtype) = (Self.series, Self.anime)
        default: return nil
        }
        var title = base(id: item.workId, name: item.title, type: type, subtype: subtype, year: item.releaseYear,
                         rating: item.rating, state: Self.state(mediaState: item.mediaStateTypeId))
        title.posterURL = url(item.posterUrl)
        return title
    }

    func card(_ item: DTO.OwnRequest, request: RequestState) -> Title {
        var title = base(id: item.workId, name: item.canonicalTitle, type: item.mediaTypeId, subtype: item.mediaSubtypeId,
                          year: nil, rating: nil, state: request.titleState ?? .missing)
        title.posterURL = url(item.posterUrl)
        title.requestID = request.id
        return title
    }

    /// Nil for a state this app does not know.
    static func request(_ state: DTO.RequestState) -> RequestState? {
        RequestState.Kind(rawValue: state.requestStateTypeId).map {
            RequestState(id: state.id, kind: $0, percent: state.progressPercent, language: state.searchLanguage ?? "",
                         found: state.foundLanguages ?? [])
        }
    }

    func head(_ work: DTO.Work, canRequest: Bool) -> WorkHead {
        var title = base(id: work.id, name: work.canonicalTitle, type: work.mediaTypeId, subtype: work.mediaSubtypeId,
                          year: work.releaseYear, rating: work.rating,
                          state: Self.state(availability: work.availabilityStateId, units: work.availableUnits))
        title.posterURL = url(work.posterUrl)
        title.backdropURL = url(work.backdropUrl) ?? title.posterURL
        title.overview = work.overview.flatMap { $0.isEmpty ? nil : $0 }
        title.watchlisted = work.isWatchlisted
        if !title.isMovie {
            title.episodes = Self.episodes(availability: work.availabilityStateId, available: work.availableUnits,
                                           monitored: work.monitoredUnits)
        }
        // Request statuses 1 to 5: open, approved, searching, downloading, importing.
        let running = work.requestStatusTypeId.map { (1...5).contains($0) } ?? false
        return WorkHead(title: title, runtimeMinutes: work.runtimeMinutes.flatMap { $0 > 0 ? $0 : nil },
                        seemsAvailable: title.state == .available, isRequestable: canRequest && (work.isRequestable ?? false),
                        isRequested: running)
    }

    func episode(_ episode: DTO.Episode) -> Episode {
        var progress: Double?
        if episode.isCompleted {
            progress = 1
        } else if let position = episode.resumePositionMs, let total = episode.durationMs, position > 0, total > 0 {
            progress = Self.fraction(position, of: total)
        }
        return Episode(id: String(episode.id), season: episode.seasonNumber, number: episode.number,
                       name: episode.title.flatMap { $0.isEmpty ? nil : $0 },
                       minutes: episode.runtimeMinutes.flatMap { $0 > 0 ? $0 : nil }, imageURL: url(episode.imageUrl),
                       progress: progress, isCompleted: episode.isCompleted, isPlayable: episode.mediaAssetId != nil,
                       assetID: episode.mediaAssetId)
    }

    static func editions(_ versions: [DTO.Version]) -> [Edition] {
        versions.filter { $0.isAvailable && $0.fileCount > 0 && $0.mediaAssetTypeId == videoAsset }
            .map { Edition(audio: $0.audioLanguages ?? [], subtitles: $0.subtitleLanguages ?? []) }
    }

    func cast(_ credits: [DTO.Credit]) -> [CastMember] {
        var seen: Set<Int64> = []
        return credits.filter { seen.insert($0.personId).inserted }.map {
            CastMember(id: String($0.personId), name: $0.name, role: $0.credit.flatMap { $0.isEmpty ? nil : $0 },
                       roleID: $0.personRoleId, imageURL: url($0.imageUrl))
        }
    }

    func related(_ relations: [DTO.Relation]) -> [Title] {
        StartRows.distinct(relations.filter { Self.isVideo($0.mediaTypeId) }.map {
            var title = base(id: $0.relatedWorkId, name: $0.title, type: $0.mediaTypeId, subtype: $0.mediaSubtypeId,
                              year: $0.releaseYear, rating: nil,
                              state: Self.state(availability: $0.availabilityStateId, units: $0.availableUnits))
            title.posterURL = url($0.posterUrl)
            if !title.isMovie {
                title.episodes = Self.episodes(availability: $0.availabilityStateId, available: $0.availableUnits,
                                               monitored: $0.monitoredUnits)
            }
            return title
        })
    }
}
