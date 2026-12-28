import Foundation
import Observation

struct TitlePage: Equatable, Sendable {
    var titles: [Title]
    var hasMore: Bool
}

/// The pages of one list, one behind the other. A title is never in it twice, and a failed page is asked again.
@MainActor @Observable
final class TitleList {
    typealias Fetch = @Sendable (_ page: Int) async throws -> TitlePage

    private(set) var titles: [Title] = []
    private(set) var hasLoaded = false
    private(set) var hasMore = false
    /// The first page failed last time; `titles` are then what was there before.
    private(set) var failure: APIError?
    private(set) var moreFailed = false
    /// Counts the pages that arrived; the end of the grid asks again when it changes.
    private(set) var turn = 0
    @ObservationIgnored private var fetch: Fetch
    @ObservationIgnored private var nextPage = 1
    @ObservationIgnored private var generation = 0
    @ObservationIgnored private var isLoading = false
    @ObservationIgnored private var lostOne = false
    @ObservationIgnored var onUnauthorized: () -> Void = {}
    /// What the app knows better than a page that was on its way.
    @ObservationIgnored var adjust: (Title) -> Title = { $0 }

    init(fetch: @escaping Fetch) {
        self.fetch = fetch
    }

    /// Another question: forgets the titles and whatever is still on its way.
    func restart(_ fetch: @escaping Fetch) {
        self.fetch = fetch
        generation += 1
        titles = []
        (hasLoaded, hasMore, isLoading, moreFailed, lostOne) = (false, false, false, false, false)
        failure = nil
    }

    /// A first page that is already there.
    func seed(_ page: TitlePage) {
        generation += 1
        titles = StartRows.distinct(page.titles)
        (hasLoaded, hasMore, isLoading, nextPage) = (true, page.hasMore, false, 2)
        failure = nil
        turn += 1
    }

    func loadIfNeeded() async {
        if !hasLoaded && !isLoading { await reload() }
    }

    /// From the first page. Runs to its end even when the view that asked goes away.
    func reload() async {
        generation += 1
        let asked = generation
        let fetch = fetch
        (isLoading, moreFailed) = (true, false)
        await Task {
            do {
                let page = try await fetch(1)
                guard asked == generation else { return }
                titles = StartRows.distinct(page.titles.map(adjust))
                (nextPage, hasMore, lostOne) = (2, page.hasMore, false)
                failure = nil
                turn += 1
            } catch is CancellationError {
                if asked == generation { isLoading = false }
                return
            } catch {
                guard asked == generation else { return }
                let error = error as? APIError ?? .invalidResponse
                if error == .unauthorized { onUnauthorized() }
                failure = error
            }
            (isLoading, hasLoaded) = (false, true)
        }.value
    }

    func loadMore() async {
        guard hasLoaded, hasMore, !isLoading else { return }
        let asked = generation
        // After a title left the list the server's pages moved up by one, so the last page is read again.
        let number = lostOne ? max(1, nextPage - 1) : nextPage
        (isLoading, moreFailed) = (true, false)
        do {
            let page = try await fetch(number)
            guard asked == generation else { return }
            let known = Set(titles.map(\.id))
            titles += StartRows.distinct(page.titles).filter { !known.contains($0.id) }.map(adjust)
            (nextPage, hasMore, lostOne) = (number + 1, page.hasMore, false)
            turn += 1
        } catch {
            guard asked == generation else { return }
            if error as? APIError == .unauthorized { onUnauthorized() }
            moreFailed = !(error is CancellationError)
        }
        isLoading = false
    }

    func update(_ id: String, _ change: (inout Title) -> Void) {
        for index in titles.indices where titles[index].id == id { change(&titles[index]) }
    }

    /// New on top, where the list is loaded; a known one stays where it is.
    func insert(_ title: Title) {
        if hasLoaded && !titles.contains(where: { $0.id == title.id }) { titles.insert(title, at: 0) }
    }

    /// The server's list is now one shorter.
    func serverLostOne() {
        lostOne = true
    }
}
