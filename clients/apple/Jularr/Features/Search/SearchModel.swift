import Foundation
import Observation
import OSLog

/// What is typed, what was found and what was searched before. Only the newest question may answer.
@MainActor @Observable
final class SearchModel {
    static let pause = Duration.milliseconds(400)
    /// Suggestions that take longer are not waited for; the search goes ahead.
    static let patience = Duration.seconds(2)
    /// The server suggests nothing for less.
    static let minimumLength = 2

    enum Phase: Equatable { case start, suggesting, searching, results, nothing, failed(APIError) }

    private(set) var query = ""
    private(set) var kind: TitleKind?
    private(set) var phase = Phase.start
    private(set) var suggestions: [Title] = []
    private(set) var results = SearchResults()
    private(set) var recents: RecentSearches
    /// The last further page did not come.
    private(set) var moreFailed = false
    /// Counts the further pages that arrived; the end of the results asks again when it changes.
    private(set) var turn = 0
    @ObservationIgnored private var moreTask: Task<Void, Never>?
    @ObservationIgnored private var isLoadingMore = false
    /// What was typed never stands in it.
    private static let log = Logger(subsystem: "de.juloc.jularr", category: "search")
    private let source: any TitleSource
    private let debounce: Duration
    private let patience: Duration
    @ObservationIgnored private var generation = 0
    @ObservationIgnored private var task: Task<Void, Never>?
    @ObservationIgnored var onUnauthorized: () -> Void = {}

    init(source: any TitleSource, recents: RecentSearches = RecentSearches(), debounce: Duration = SearchModel.pause,
         patience: Duration = SearchModel.patience) {
        self.source = source
        self.recents = recents
        self.debounce = debounce
        self.patience = patience
    }

    private var text: String { query.trimmingCharacters(in: .whitespacesAndNewlines) }

    /// Suggests after a pause; where there is nothing to suggest, it searches.
    func type(_ value: String) {
        guard value != query else { return }
        query = value
        ask(after: debounce, suggesting: true)
    }

    /// The keyboard's search key, or a last search tapped.
    func submit() {
        recents.add(text)
        ask(after: .zero, suggesting: false)
    }

    func search(for value: String) {
        query = value
        submit()
    }

    func setKind(_ value: TitleKind?) {
        guard value != kind else { return }
        kind = value
        ask(after: .zero, suggesting: false)
    }

    func retry() {
        ask(after: .zero, suggesting: false)
    }

    /// The next pages of the results on screen. Runs to its end even when the view that asked goes away; another
    /// question drops it.
    func loadMore() async {
        guard phase == .results, let pages = results.next, !isLoadingMore else { return }
        let (asked, text, kind) = (generation, self.text, self.kind)
        (isLoadingMore, moreFailed) = (true, false)
        let task = Task {
            do {
                let more = try await source.moreResults(text, kind: kind, at: pages)
                guard asked == generation else { return }
                results.append(more)
                turn += 1
            } catch {
                guard asked == generation else { return }
                if error as? APIError == .unauthorized { onUnauthorized() }
                moreFailed = !(error is CancellationError)
            }
            isLoadingMore = false
        }
        moreTask = task
        await task.value
    }

    /// A title was opened from what this text found.
    func record() {
        recents.add(text)
    }

    func remove(recent: String) { recents.remove(recent) }
    func clearRecents() { recents.clear() }

    /// Waits for the running question; for the tests.
    func settle() async {
        await task?.value
    }

    func update(_ id: String, _ change: (inout Title) -> Void) {
        results.update(id, change)
        for index in suggestions.indices where suggestions[index].id == id { change(&suggestions[index]) }
    }

    /// A screen that is already filled, for the demo.
    func seed(query: String, results: SearchResults) {
        self.query = query
        self.results = results
        phase = results.isEmpty ? .nothing : .results
    }

    func seed(recents texts: [String]) {
        for text in texts.reversed() { recents.add(text) }
    }

    /// None when they take longer than the viewer should wait.
    private nonisolated static func suggestions(_ text: String, kind: TitleKind?, from source: any TitleSource,
                                                within patience: Duration) async throws -> [Title] {
        try await withThrowingTaskGroup(of: [Title].self) { group in
            group.addTask { try await source.suggestions(text, kind: kind) }
            group.addTask {
                try await Task.sleep(for: patience)
                return []
            }
            defer { group.cancelAll() }
            return try await group.next() ?? []
        }
    }

    private func ask(after wait: Duration, suggesting: Bool) {
        generation += 1
        task?.cancel()
        moreTask?.cancel()
        (isLoadingMore, moreFailed) = (false, false)
        let (asked, text, kind) = (generation, self.text, self.kind)
        guard !text.isEmpty, !suggesting || text.count >= Self.minimumLength else {
            (phase, suggestions, results) = (.start, [], SearchResults())
            return
        }
        Self.log.notice("asks \(asked): \(text.count) characters")
        // Old suggestions stay while the next ones are on their way.
        if phase != .suggesting || !suggesting { phase = .searching }
        task = Task {
            do {
                if wait > .zero { try await Task.sleep(for: wait) }
                if suggesting {
                    var found: [Title] = []
                    do {
                        found = try await Self.suggestions(text, kind: kind, from: source, within: patience)
                    } catch {
                        // The search itself comes next and shows what is wrong.
                        Self.log.error("suggestions \(asked): \(String(describing: error), privacy: .public)")
                    }
                    guard asked == generation else { return }
                    Self.log.notice("suggestions \(asked): \(found.count) titles")
                    if !found.isEmpty {
                        (suggestions, phase) = (found, .suggesting)
                        return
                    }
                    phase = .searching
                }
                for try await found in source.search(text, kind: kind) {
                    guard asked == generation else { return }
                    Self.log.notice("search \(asked): \(found.all.count) titles, online \(String(describing: found.online), privacy: .public)")
                    (results, phase) = (found, found.isEmpty ? .nothing : .results)
                }
            } catch is CancellationError {
            } catch {
                guard asked == generation else { return }
                Self.log.error("search \(asked): \(String(describing: error), privacy: .public)")
                let error = error as? APIError ?? .invalidResponse
                if error == .unauthorized { onUnauthorized() }
                phase = .failed(error)
            }
        }
    }
}
