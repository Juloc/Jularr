import Foundation
import OSLog

/// Library, watchlist and search of the server.
extension ServerTitleSource {
    /// Neither what was searched nor the server's address stands in it.
    private static let log = Logger(subsystem: "de.juloc.jularr", category: "search")

    static let pageSize = 48
    /// The most ids in one question, so its address stays well below the usual limit of 8 KB.
    static let presenceLimit = 200

    /// Video only; a type lists its titles without subtype, so anime is asked as a subtype.
    static func typeItems(_ kind: TitleKind?) -> [URLQueryItem] {
        let types: [Int] = switch kind {
        case nil: [1, 2]
        case .movie?: [1]
        case .series?: [2]
        case .anime?: []
        }
        return types.map { URLQueryItem(name: "mediaTypeIds", value: String($0)) }
            + (kind == nil || kind == .anime ? [URLQueryItem(name: "mediaSubtypeIds", value: "1")] : [])
    }

    static func libraryItems(_ filter: LibraryFilter, page: Int, query: String? = nil) -> [URLQueryItem] {
        var items = [URLQueryItem(name: "page", value: String(page)), URLQueryItem(name: "pageSize", value: String(pageSize)),
                     URLQueryItem(name: "librarySortTypeId", value: String(filter.sort.rawValue))] + typeItems(filter.kind)
        if let query { items.append(URLQueryItem(name: "query", value: query)) }
        if let genre = filter.genre { items.append(URLQueryItem(name: "genres", value: genre)) }
        items += (filter.language?.raw ?? []).map { URLQueryItem(name: "audioLanguages", value: $0) }
        if let seen = filter.seen.progressStateID { items.append(URLQueryItem(name: "progressStateId", value: String(seen))) }
        return items
    }

    /// The server reads a plus as a space, so it is encoded too.
    static func path(_ path: String, _ items: [URLQueryItem]) -> String {
        var components = URLComponents()
        components.queryItems = items
        let query = components.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B") ?? ""
        return query.isEmpty ? path : "\(path)?\(query)"
    }

    private func page(_ path: String) async throws -> TitlePage {
        let answer = try await client.get(DTO.Page<DTO.WorkCard>.self, path)
        return TitlePage(titles: answer.items.compactMap(mapping.card), hasMore: answer.items.count >= Self.pageSize)
    }

    func library(_ filter: LibraryFilter, page number: Int) async throws -> TitlePage {
        try await page(Self.path("/api/v1/library", Self.libraryItems(filter, page: number)))
    }

    func watchlist(page number: Int) async throws -> TitlePage {
        let items = [URLQueryItem(name: "page", value: String(number)), URLQueryItem(name: "pageSize", value: String(Self.pageSize))]
            + Self.typeItems(nil)
        var answer = try await page(Self.path("/api/v1/watchlist", items))
        for index in answer.titles.indices { answer.titles[index].watchlisted = true }
        return answer
    }

    func personWorks(_ id: String, page number: Int) async throws -> TitlePage {
        guard let person = Int64(id), person > 0 else { throw APIError.invalidResponse }
        let items = [URLQueryItem(name: "page", value: String(number)), URLQueryItem(name: "pageSize", value: String(Self.pageSize))]
        return try await page(Self.path("/api/v1/people/\(person)/works", items))
    }

    func presence(of ids: [String]) async throws -> [String: WorkPresence] {
        let numbers = ids.compactMap { Int64($0) }.filter { $0 > 0 }
        var found: [String: WorkPresence] = [:]
        for start in stride(from: 0, to: numbers.count, by: Self.presenceLimit) {
            let batch = numbers[start..<min(start + Self.presenceLimit, numbers.count)]
            let items = batch.map { URLQueryItem(name: "workIds", value: String($0)) }
            let answer = try await client.get([DTO.Availability].self, Self.path("/api/v1/library/availability", items))
            for item in answer { found[String(item.id)] = ServerMapping.presence(item) }
        }
        return found
    }

    func suggestions(_ text: String, kind: TitleKind?) async throws -> [Title] {
        struct Body: Encodable { let query: String; let scopeSlug: String? }
        let scope: String? = switch kind {
        case nil: nil
        case .movie?: "movies"
        case .series?: "series"
        case .anime?: "anime"
        }
        let answer = try await post([DTO.Suggestion].self, "/api/v1/discover/suggestions", Body(query: text, scopeSlug: scope))
        return StartRows.distinct(answer.compactMap { mapping.card($0) })
    }

    func search(_ text: String, kind: TitleKind?) -> AsyncThrowingStream<SearchResults, any Error> {
        AsyncThrowingStream { output in
            let task = Task {
                do {
                    output.yield(try await everything(text, kind: kind) { output.yield($0) })
                    output.finish()
                } catch {
                    output.finish(throwing: error)
                }
            }
            output.onTermination = { _ in task.cancel() }
        }
    }

    /// Library, films and series, and anime are asked side by side, and the library's hits do not wait for the others.
    /// One that fails does not hide the others; only when nothing answered, or nothing is left to show, is it an error.
    private func everything(_ text: String, kind: TitleKind?, early: (SearchResults) -> Void) async throws -> SearchResults {
        async let library = attempt("library") { try await ownHits(text, kind: kind, page: 1) }
        async let video = attempt("films", if: kind != .anime) { try await videoHits(text, kind: kind, page: 1) }
        async let anime = attempt("anime", if: kind == nil || kind == .anime) { try await animeHits(text) }
        let own = await library
        if case .success(let page)? = own, !page.titles.isEmpty {
            early(SearchOrder.join(library: page.titles, outside: [], online: .asking))
        }
        let films = await video
        let outside = [films, await anime].compactMap { $0 }

        var failures: [Error] = []
        if case .failure(let error)? = own { failures.append(error) }
        for case .failure(let error) in outside { failures.append(error) }
        if let gone = failures.first(where: { $0 as? APIError == .unauthorized || $0 is CancellationError }) { throw gone }
        let ownPage = try? own?.get()
        let ownTitles = ownPage?.titles ?? []
        let others = outside.map { (try? $0.get()) ?? [] }
        if let first = failures.first, ownTitles.isEmpty, others.allSatisfy(\.isEmpty) { throw first }
        let silent = !outside.isEmpty && outside.allSatisfy { (try? $0.get()) == nil }
        var results = SearchOrder.join(library: ownTitles, outside: others, online: silent ? .silent : .answered)
        // The anime catalog answers once; the library and the films and series have pages.
        let filmsFound = (try? films?.get())?.isEmpty == false
        results.next = SearchPages(library: ownPage?.hasMore == true ? 2 : nil, online: filmsFound ? 2 : nil).orNil
        return results
    }

    func moreResults(_ text: String, kind: TitleKind?, at pages: SearchPages) async throws -> MoreResults {
        async let library = attempt("library", if: pages.library != nil) {
            try await ownHits(text, kind: kind, page: pages.library ?? 1)
        }
        async let video = attempt("films", if: pages.online != nil) {
            try await videoHits(text, kind: kind, page: pages.online ?? 1)
        }
        let own = await library
        let films = await video

        var more = MoreResults(next: pages)
        var failures: [Error] = []
        switch own {
        case .success(let page)?:
            more.library = page.titles
            more.next.library = page.hasMore ? pages.library.map { $0 + 1 } : nil
        case .failure(let error)?: failures.append(error)
        case nil: break
        }
        switch films {
        case .success(let titles)?:
            more.online = titles
            more.next.online = pages.online.map { $0 + 1 }
        case .failure(let error)?: failures.append(error)
        case nil: break
        }
        if let gone = failures.first(where: { $0 as? APIError == .unauthorized || $0 is CancellationError }) { throw gone }
        if let first = failures.first, more.library.isEmpty, (more.online ?? []).isEmpty { throw first }
        return more
    }

    private func attempt<Value: Sendable>(_ name: StaticString, if wanted: Bool = true,
                                          _ load: () async throws -> Value) async -> Result<Value, Error>? {
        guard wanted else { return nil }
        do {
            return .success(try await load())
        } catch {
            if !(error is CancellationError) {
                Self.log.error("\(name, privacy: .public): \(String(describing: error), privacy: .public)")
            }
            return .failure(error)
        }
    }

    private func ownHits(_ text: String, kind: TitleKind?, page number: Int) async throws -> TitlePage {
        let filter = LibraryFilter(kind: kind)
        return try await page(Self.path("/api/v1/library", Self.libraryItems(filter, page: number, query: text)))
    }

    private func videoHits(_ text: String, kind: TitleKind?, page number: Int) async throws -> [Title] {
        struct Body: Encodable { let query: String; let mediaTypeId: Int?; let page: Int }
        let type: Int? = switch kind {
        case .movie?: 1
        case .series?: 2
        default: nil
        }
        let found = try await post([DTO.Discover].self, "/api/v1/discover/search", Body(query: text, mediaTypeId: type, page: number))
        return found.filter { ServerMapping.isVideo($0.mediaTypeId) }.map { mapping.card($0) }
    }

    private func animeHits(_ text: String) async throws -> [Title] {
        struct Body: Encodable { let mediaTypeId: Int; let query: String; let mediaSubtypeId: Int }
        let found = try await post([DTO.Catalog].self, "/api/v1/discover/catalog/search",
                                   Body(mediaTypeId: 2, query: text, mediaSubtypeId: 1))
        return found.map { mapping.card($0, type: 2) }
    }

    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions {
        let answer = try await client.get(DTO.FilterOptions.self, Self.path("/api/v1/library/filter-options", Self.typeItems(kind)))
        return FilterOptions(genres: answer.genres, languages: LanguageChoice.group(answer.audioLanguages))
    }
}
