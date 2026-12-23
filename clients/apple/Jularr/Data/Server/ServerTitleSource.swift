import Foundation

/// The titles of the signed-in account's server, loaded as the TV app loads them.
struct ServerTitleSource: TitleSource {
    let client: APIClient
    let mapping: ServerMapping
    /// Holds what was shown last; nil keeps nothing.
    var snapshot: StartSnapshot?

    init(client: APIClient, place: @escaping @Sendable (String, String) -> String = { "S\($0) E\($1)" },
         snapshot: StartSnapshot? = nil) {
        self.client = client
        mapping = ServerMapping(origin: client.origin, place: place)
        self.snapshot = snapshot
    }

    var playback: any PlaybackSource { ServerPlayback(client: client) }
    var settings: any SettingsSource { ServerSettings(client: client) }

    func continueWatching() async throws -> [Title]? { try await continueItems() }
    func recentlyAdded() async throws -> [Title]? { try await library() }

    func remembered() async -> StartData? { snapshot?.read() }
    func remember(_ data: StartData) async { snapshot?.write(data) }

    // MARK: Start

    private static let libraryPage = "/api/v1/library?page=1&pageSize=48&mediaTypeIds=1&mediaTypeIds=2&mediaSubtypeIds=1"
    private static let tasteScopes = ["movies", "series", "anime"]

    /// Every part loads on its own, so one failing part never hides another.
    func start() -> AsyncStream<StartPart> {
        AsyncStream { output in
            let task = Task {
                await withTaskGroup(of: Void.self) { group in
                    group.addTask { await settle(.library, output) { .library(try await library()) } }
                    group.addTask { await settle(.continueWatching, output) { .continueItems(try await continueItems()) } }
                    group.addTask { await settle(.requested, output) { .requested(try await requested()) } }
                    group.addTask { await settle(.taste, output) { .taste(try await taste()) } }
                    group.addTask { await layoutAndFeeds(output) }
                }
                output.finish()
            }
            output.onTermination = { _ in task.cancel() }
        }
    }

    private func settle(_ source: StartSource, _ output: AsyncStream<StartPart>.Continuation,
                        _ load: () async throws -> StartPart) async {
        do {
            output.yield(try await load())
        } catch is CancellationError {
        } catch {
            output.yield(.failed(source, error as? APIError ?? .invalidResponse))
        }
    }

    private func library() async throws -> [Title] {
        try await client.get(DTO.Page<DTO.WorkCard>.self, Self.libraryPage).items.compactMap(mapping.card)
    }

    private func continueItems() async throws -> [Title] {
        StartRows.distinct(try await client.get([DTO.Continue].self, "/api/v1/continue").compactMap(mapping.card))
    }

    private func taste() async throws -> [[Title]] {
        struct Body: Encodable { let scopeSlugs: [String] }
        let shelves = try await post([DTO.TasteShelf].self, "/api/v1/discover/taste", Body(scopeSlugs: Self.tasteScopes))
        return shelves.filter { $0.genreId == nil }.map { shelf in
            shelf.items.map { mapping.card($0) } + shelf.catalogItems.map { mapping.card($0, type: 2) }
        }
    }

    /// Video titles only; a rejected or cancelled one is gone, a finished one stays for two weeks.
    private func requested() async throws -> [Title] {
        let list = try await client.get(DTO.Page<DTO.OwnRequest>.self, "/api/v1/requests?page=1&pageSize=25").items
        let since = Date.now.addingTimeInterval(-14 * 24 * 60 * 60)
        var seen: Set<Int64> = []
        let listed = list.filter { item in
            ServerMapping.isVideo(item.mediaTypeId) && item.acquisitionRequestStatusTypeId != 7 && item.acquisitionRequestStatusTypeId != 9
                && (item.acquisitionRequestStatusTypeId != 6 || (item.latestStepAt ?? item.createdAt) > since)
                && seen.insert(item.workId).inserted
        }
        return try await concurrently(listed, limit: 4) { item -> Title? in
            let request: RequestState?
            switch item.acquisitionRequestStatusTypeId {
            case 1: request = RequestState(id: item.id, kind: .approval)
            case 6: request = RequestState(id: item.id, kind: .done)
            default: request = try? await requestState(String(item.workId))
            }
            return request.map { mapping.card(item, request: $0) }
        }.compactMap { $0 }
    }

    private func layoutAndFeeds(_ output: AsyncStream<StartPart>.Continuation) async {
        do {
            let layout = try await readLayout()
            output.yield(.layout(layout))
            await settle(.feeds, output) { try await feeds(layout, output) }
        } catch is CancellationError {
        } catch {
            output.yield(.failed(.layout, error as? APIError ?? .invalidResponse))
        }
    }

    /// The server's TV list; an older server's own shelves; else the default ones. Only being signed out or away is an error.
    private func readLayout() async throws -> StartLayout {
        do {
            let rows = try await client.get([DTO.HomeRow].self, "/api/v1/tv/home")
            return .server(rows.map { .init(kind: $0.kind, title: $0.title, scopeSlug: $0.scopeSlug, feedTypeID: $0.discoverFeedTypeId) })
        } catch APIError.notFound, APIError.forbidden {
        }
        let shelves = try? await client.get([DTO.HomeShelf].self, "/api/v1/home/layout")
        let known = shelves?.filter { !$0.isHidden }.map(\.homeShelfTypeId) ?? StartLayout.defaultShelves
        return .shelves(StartRows.distinctNumbers(known.filter { StartLayout.defaultShelves.contains($0) }))
    }

    /// The stored shelves first, then what only a provider can answer. Trending is always loaded, for the Top 10.
    private func feeds(_ layout: StartLayout, _ output: AsyncStream<StartPart>.Continuation) async throws -> StartPart {
        let wanted: Set<String>? = switch layout {
        case .server(let rows):
            Set(rows.filter { $0.kind == "discover" }.compactMap { row in
                row.scopeSlug.flatMap { scope in row.feedTypeID.map { "\(scope):\($0)" } }
            })
        case .shelves(let order): order.contains(StartLayout.shelfDiscover) ? nil : []
        }
        func allowed(_ scope: DTO.Scope, _ feed: Int) -> Bool {
            guard let wanted else { return (1...4).contains(feed) }
            return feed == StartRows.trending || wanted.contains("\(scope.slug):\(feed)")
        }

        let scopes = try await client.get([DTO.Scope].self, "/api/v1/discover/scopes").filter { ServerMapping.isVideo($0.mediaTypeId) }
        if scopes.isEmpty { return .feeds([], final: true, failed: []) }
        let stored = (try? await post([DTO.Shelf].self, "/api/v1/discover/shelves", [String: String]())) ?? []

        @Sendable func feed(_ scope: DTO.Scope, _ type: Int, _ items: [DTO.Discover], _ catalog: [DTO.Catalog]) -> Feed? {
            let isAnime = scope.mediaSubtypeId == 1
            let cards = scope.isCatalog
                ? catalog.sorted { $0.mediaStateTypeId == 3 && $1.mediaStateTypeId != 3 }.map { mapping.card($0, type: scope.mediaTypeId) }
                : items.filter { $0.mediaTypeId == scope.mediaTypeId }.map { mapping.card($0, anime: isAnime) }
            if cards.isEmpty { return nil }
            return Feed(scope: scope.slug, feedType: type, isMovie: scope.mediaTypeId == 1, isAnime: isAnime,
                        cards: StartRows.distinct(cards))
        }

        let pairs = scopes.flatMap { scope in
            StartRows.distinctNumbers(scope.feeds).sorted().filter { allowed(scope, $0) }.map { (scope: scope, type: $0) }
        }
        let known = pairs.compactMap { pair in
            stored.first { $0.scopeSlug == pair.scope.slug && $0.discoverFeedTypeId == pair.type }
                .flatMap { feed(pair.scope, pair.type, $0.items, $0.catalogItems) }
        }
        output.yield(.feeds(known, final: false, failed: []))

        let missing = pairs.filter { pair in
            (pair.scope.isCatalog || pair.scope.mediaSubtypeId == nil) && !known.contains { $0.key == "\(pair.scope.slug):\(pair.type)" }
        }
        let answers = try await concurrently(missing, limit: 4) { pair -> (key: String, feed: Feed?, failed: Bool) in
            let key = "\(pair.scope.slug):\(pair.type)"
            struct Body: Encodable { let mediaTypeId: Int; let discoverFeedTypeId: Int; let mediaSubtypeId: Int? }
            let body = Body(mediaTypeId: pair.scope.mediaTypeId, discoverFeedTypeId: pair.type,
                            mediaSubtypeId: pair.scope.isCatalog ? pair.scope.mediaSubtypeId : nil)
            do {
                if pair.scope.isCatalog {
                    let entries = try await post([DTO.Catalog].self, "/api/v1/discover/catalog/feed", body)
                    return (key, feed(pair.scope, pair.type, [], entries), false)
                }
                let items = try await post([DTO.Discover].self, "/api/v1/discover/feed", body)
                return (key, feed(pair.scope, pair.type, items, []), false)
            } catch APIError.unauthorized {
                throw APIError.unauthorized
            } catch is CancellationError {
                throw CancellationError()
            } catch {
                return (key, nil, true)
            }
        }
        let all = pairs.compactMap { pair -> Feed? in
            let key = "\(pair.scope.slug):\(pair.type)"
            return known.first { $0.key == key } ?? answers.first { $0.key == key }?.feed
        }
        return .feeds(all, final: true, failed: Set(answers.filter(\.failed).map(\.key)))
    }

    // MARK: Details

    func details(_ id: String) -> AsyncStream<DetailsPart> {
        AsyncStream { output in
            let task = Task {
                if let workID = Int64(id) { await loadDetails(workID, output) }
                output.finish()
            }
            output.onTermination = { _ in task.cancel() }
        }
    }

    private func loadDetails(_ id: Int64, _ output: AsyncStream<DetailsPart>.Continuation) async {
        let base = "/api/v1/works/\(id)"
        await withTaskGroup(of: Void.self) { group in
            group.addTask { await part(output) { .request(try await requestState(String(id))) } }
            group.addTask { await part(output) { .resume(try await resume(id)) } }
            group.addTask {
                // A title without details takes them from its catalog first; the page shows what there is even if that fails.
                _ = try? await post(DTO.Opened.self, "\(base)/open", [String: String]())
                let capabilities = try? await client.get(DTO.Capabilities.self, "/api/v1/instance/capabilities")
                async let cast: Void = part(output) { .cast(mapping.cast(try await client.get([DTO.Credit].self, "\(base)/credits"))) }
                async let related: Void = part(output) {
                    if capabilities?.modules.contains("Franchises") == false { return .related([]) }
                    return .related(mapping.related(try await client.get([DTO.Relation].self, "\(base)/relations")))
                }
                do {
                    let work = try await client.get(DTO.Work.self, base)
                    let canRequest = capabilities.map {
                        $0.modules.contains("Requests") && $0.permissions.contains("profile.requests.update")
                    } ?? true
                    let head = mapping.head(work, canRequest: canRequest)
                    output.yield(.head(head))
                    if head.title.isMovie {
                        await part(output) {
                            let page = try await client.get(DTO.Page<DTO.Version>.self, "\(base)/availability?page=1&pageSize=100")
                            return .editions(ServerMapping.editions(page.items))
                        }
                    } else {
                        await part(output) { .seasons(try await seasons(id)) }
                    }
                } catch APIError.unauthorized {
                    output.yield(.unauthorized)
                } catch is CancellationError {
                } catch {
                    output.yield(.headFailed(error as? APIError ?? .invalidResponse))
                }
                _ = await (cast, related)
            }
        }
    }

    /// An extra: when it fails the page stays as it is.
    private func part(_ output: AsyncStream<DetailsPart>.Continuation, _ load: () async throws -> DetailsPart) async {
        do {
            output.yield(try await load())
        } catch APIError.unauthorized {
            output.yield(.unauthorized)
        } catch {
        }
    }

    private func resume(_ id: Int64) async throws -> WorkResume? {
        let item = try await client.get([DTO.Continue].self, "/api/v1/continue")
            .first { $0.workId == id && $0.mediaAssetTypeId == 1 && $0.positionMs > 0 }
        return item.map { WorkResume(assetID: $0.mediaAssetId, resume: mapping.resume($0)) }
    }

    private func seasons(_ id: Int64) async throws -> [Season] {
        let numbers = try await client.get([DTO.Season].self, "/api/v1/works/\(id)/seasons").map(\.seasonNumber)
        return try await concurrently(numbers, limit: 4) { number in
            let episodes = try await client.get([DTO.Episode].self, "/api/v1/works/\(id)/seasons/\(number)/episodes")
            return Season(number: number, episodes: episodes.map(mapping.episode))
        }.filter { !$0.episodes.isEmpty }
    }

    // MARK: Actions

    private func workID(_ id: String) throws -> Int64 {
        guard let number = Int64(id), number > 0 else { throw APIError.invalidResponse }
        return number
    }

    func isWatchlisted(_ id: String) async throws -> Bool {
        let number = try workID(id)
        return try await client.get(DTO.Work.self, "/api/v1/works/\(number)").isWatchlisted
    }

    func setWatchlisted(_ id: String, _ watchlisted: Bool) async throws {
        struct Body: Encodable { let isWatchlisted: Bool }
        let number = try workID(id)
        try await change("/api/v1/watchlist/\(number)", method: "PUT", Body(isWatchlisted: watchlisted))
    }

    func removeFromContinue(_ id: String) async throws {
        let number = try workID(id)
        try await change("/api/v1/continue/\(number)", method: "DELETE", Optional<String>.none)
    }

    func request(_ id: String) async throws {
        let locales = try await client.get([DTO.Locale].self, "/api/v1/localization/locales")
            .map { RequestLocale(id: $0.id, code: $0.locale) }
        let preferences = try? await client.get(DTO.Preferences.self, "/api/v1/playback/preferences")
        guard let locale = RequestLocale.pick(locales, wanted: preferences?.audioLanguage ?? preferences?.profileLanguage) else {
            throw APIError.invalidResponse
        }
        struct Body: Encodable { let uiLocaleId: Int64 }
        let number = try workID(id)
        _ = try await post(DTO.Created.self, "/api/v1/works/\(number)/requests", Body(uiLocaleId: locale.id))
    }

    func changeLanguage(request: Int64, to language: String) async throws {
        try await change("/api/v1/requests/\(request)", method: "PUT", ["language": language])
    }

    func keepSearching(request: Int64) async throws {
        try await change("/api/v1/requests/\(request)", method: "PUT", ["keepSearching": true])
    }

    func withdraw(request: Int64) async throws {
        try await change("/api/v1/requests/\(request)/withdraw", method: "PUT", [String: String]())
    }

    func requestState(_ id: String) async throws -> RequestState? {
        do {
            let number = try workID(id)
            return ServerMapping.request(try await client.get(DTO.RequestState.self, "/api/v1/works/\(number)/request-state"))
        } catch APIError.notFound {
            return nil
        }
    }

    // MARK: Requests

    func post<Value: Decodable>(_ type: Value.Type, _ path: String, _ body: some Encodable) async throws -> Value {
        try client.decode(type, from: try await client.send(path, method: "POST", body: try JSONEncoder().encode(body)).data)
    }

    private func change(_ path: String, method: String, _ body: (some Encodable)?) async throws {
        let data = try body.map { try JSONEncoder().encode($0) }
        let answer = try client.decode(DTO.Success.self, from: try await client.send(path, method: method, body: data).data)
        if !answer.success { throw APIError.invalidResponse }
    }

    /// At most `limit` at a time, answers in the order of the input.
    private func concurrently<Input: Sendable, Output: Sendable>(
        _ input: [Input], limit: Int, _ load: @escaping @Sendable (Input) async throws -> Output
    ) async throws -> [Output] {
        try await withThrowingTaskGroup(of: (Int, Output).self) { group in
            var results: [Int: Output] = [:]
            var next = 0
            while next < input.count && next < limit {
                let index = next
                group.addTask { (index, try await load(input[index])) }
                next += 1
            }
            while let finished = try await group.next() {
                results[finished.0] = finished.1
                if next < input.count {
                    let index = next
                    group.addTask { (index, try await load(input[index])) }
                    next += 1
                }
            }
            return input.indices.compactMap { results[$0] }
        }
    }
}

extension StartRows {
    static func distinctNumbers(_ numbers: [Int]) -> [Int] {
        var seen: Set<Int> = []
        return numbers.filter { seen.insert($0).inserted }
    }
}
