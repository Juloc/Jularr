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

    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions {
        let answer = try await client.get(DTO.FilterOptions.self, Self.path("/api/v1/library/filter-options", Self.typeItems(kind)))
        return FilterOptions(genres: answer.genres, languages: LanguageChoice.group(answer.audioLanguages))
    }
}
