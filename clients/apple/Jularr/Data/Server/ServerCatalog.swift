import Foundation

/// Library, watchlist and search of the server.
extension ServerTitleSource {
    static let pageSize = 48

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

    /// Library, films and series, and anime are asked side by side. One that fails does not hide the others; only when
    /// nothing answered, or nothing is left to show, is it an error.
    func search(_ text: String, kind: TitleKind?) async throws -> SearchResults {
        async let library = attempt { try await ownHits(text, kind: kind) }
        async let video = attempt(if: kind != .anime) { try await videoHits(text, kind: kind) }
        async let anime = attempt(if: kind == nil || kind == .anime) { try await animeHits(text) }
        let own = await library
        let outside = [await video, await anime].compactMap { $0 }
        let all = [own].compactMap { $0 } + outside

        let failures = all.compactMap { answer -> Error? in if case .failure(let error) = answer { error } else { nil } }
        if let gone = failures.first(where: { $0 as? APIError == .unauthorized || $0 is CancellationError }) { throw gone }
        let ownTitles = (try? own?.get()) ?? []
        let others = outside.map { (try? $0.get()) ?? [] }
        if let first = failures.first, ownTitles.isEmpty, others.allSatisfy(\.isEmpty) { throw first }
        let silent = !outside.isEmpty && outside.allSatisfy { (try? $0.get()) == nil }
        return SearchOrder.join(library: ownTitles, outside: others, onlyOwn: silent)
    }

    private func attempt(if wanted: Bool = true,
                         _ load: () async throws -> [Title]) async -> Result<[Title], Error>? {
        guard wanted else { return nil }
        do {
            return .success(try await load())
        } catch {
            return .failure(error)
        }
    }

    private func ownHits(_ text: String, kind: TitleKind?) async throws -> [Title] {
        let filter = LibraryFilter(kind: kind)
        return try await page(Self.path("/api/v1/library", Self.libraryItems(filter, page: 1, query: text))).titles
    }

    private func videoHits(_ text: String, kind: TitleKind?) async throws -> [Title] {
        struct Body: Encodable { let query: String; let mediaTypeId: Int?; let page: Int }
        let type: Int? = switch kind {
        case .movie?: 1
        case .series?: 2
        default: nil
        }
        let found = try await post([DTO.Discover].self, "/api/v1/discover/search", Body(query: text, mediaTypeId: type, page: 1))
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
