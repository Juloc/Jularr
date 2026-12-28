import Foundation
import Synchronization
import Testing
@testable import Jularr

func film(_ id: String, _ state: TitleState = .available, watchlisted: Bool? = false) -> Title {
    Title(id: id, name: id, kind: .movie, isMovie: true, state: state, watchlisted: watchlisted)
}

/// Gives the next prepared answer for each page and notes which pages were asked.
final class Pages: Sendable {
    private let answers: Mutex<[Int: [Result<TitlePage, APIError>]]>
    private let log = Mutex<[Int]>([])

    init(_ answers: [Int: [Result<TitlePage, APIError>]]) {
        self.answers = Mutex(answers)
    }

    var asked: [Int] { log.withLock { $0 } }

    func page(_ number: Int) throws -> TitlePage {
        log.withLock { $0.append(number) }
        return try answers.withLock { answers in
            guard var queue = answers[number], !queue.isEmpty else { return TitlePage(titles: [], hasMore: false) }
            let next = queue.removeFirst()
            answers[number] = queue
            return try next.get()
        }
    }
}

private func page(_ ids: [String], more: Bool) -> Result<TitlePage, APIError> {
    .success(TitlePage(titles: ids.map { film($0) }, hasMore: more))
}

@MainActor
struct PagingTests {
    private func list(_ pages: Pages) -> TitleList {
        TitleList { try pages.page($0) }
    }

    @Test func endsAtTheLastPage() async {
        let pages = Pages([1: [page(["a", "b"], more: true)], 2: [page(["c"], more: false)]])
        let list = list(pages)
        await list.loadIfNeeded()
        await list.loadMore()
        await list.loadMore()
        #expect(list.titles.map(\.id) == ["a", "b", "c"])
        #expect(!list.hasMore)
        #expect(pages.asked == [1, 2])
    }

    @Test func noTitleTwice() async {
        let pages = Pages([1: [page(["a", "b"], more: true)], 2: [page(["b", "c", "c"], more: false)]])
        let list = list(pages)
        await list.loadIfNeeded()
        await list.loadMore()
        #expect(list.titles.map(\.id) == ["a", "b", "c"])
    }

    @Test func aFailedPageIsAskedAgain() async {
        let pages = Pages([1: [page(["a"], more: true)], 2: [.failure(.unreachable), page(["b"], more: false)]])
        let list = list(pages)
        await list.loadIfNeeded()
        await list.loadMore()
        #expect(list.moreFailed)
        #expect(list.titles.map(\.id) == ["a"])
        await list.loadMore()
        #expect(!list.moreFailed)
        #expect(list.titles.map(\.id) == ["a", "b"])
        #expect(pages.asked == [1, 2, 2])
    }

    @Test func aFailedRefreshKeepsTheTitles() async {
        let pages = Pages([1: [page(["a"], more: false), .failure(.unreachable)]])
        let list = list(pages)
        await list.loadIfNeeded()
        await list.reload()
        #expect(list.titles.map(\.id) == ["a"])
        #expect(list.failure == .unreachable)
    }

    @Test func afterALostTitleTheLastPageIsReadAgain() async {
        let pages = Pages([1: [page(["a", "b"], more: true), page(["b", "c"], more: true)], 2: [page(["d"], more: false)]])
        let list = list(pages)
        await list.loadIfNeeded()
        list.serverLostOne()
        await list.loadMore()
        await list.loadMore()
        #expect(list.titles.map(\.id) == ["a", "b", "c", "d"])
        #expect(pages.asked == [1, 1, 2])
    }
}

struct FilterQueryTests {
    private func query(_ filter: LibraryFilter, page: Int = 1) -> String {
        ServerTitleSource.path("/api/v1/library", ServerTitleSource.libraryItems(filter, page: page))
    }

    @Test func nothingChosenAsksForAllVideo() {
        #expect(query(LibraryFilter()) == "/api/v1/library?page=1&pageSize=48&librarySortTypeId=1&mediaTypeIds=1&mediaTypeIds=2&mediaSubtypeIds=1")
    }

    @Test func everyChoiceIsSent() {
        let filter = LibraryFilter(kind: .series, genre: "Sci-Fi & Fantasy+",
                                   language: LanguageChoice(code: "de", raw: ["de", "ger"]), sort: .year, seen: .unwatched)
        #expect(query(filter, page: 3) == "/api/v1/library?page=3&pageSize=48&librarySortTypeId=3&mediaTypeIds=2"
            + "&genres=Sci-Fi%20%26%20Fantasy%2B&audioLanguages=de&audioLanguages=ger&progressStateId=1")
    }

    @Test func animeIsASubtype() {
        #expect(query(LibraryFilter(kind: .anime)) == "/api/v1/library?page=1&pageSize=48&librarySortTypeId=1&mediaSubtypeIds=1")
    }

    @Test func anotherTypeDropsTheGenre() {
        let filter = LibraryFilter(kind: .movie, genre: "Drama")
        #expect(filter.with(kind: .series).genre == nil)
        #expect(filter.with(kind: .movie).genre == "Drama")
    }

    @Test func languagesGroupByCode() {
        #expect(LanguageChoice.group(["de", "jpn", "ger"])
            == [LanguageChoice(code: "de", raw: ["de", "ger"]), LanguageChoice(code: "ja", raw: ["jpn"])])
    }
}
