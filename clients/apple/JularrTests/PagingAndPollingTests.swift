import Testing
@testable import Jularr

private func card(_ id: String, _ state: TitleState = .available) -> Title {
    Title(id: id, name: id, kind: .movie, isMovie: true, state: state)
}

struct SearchPagesTests {
    private func shown() -> SearchResults {
        var results = SearchResults(here: [card("1")], missing: [card("2", .missing)])
        results.next = SearchPages(library: 2, online: 2)
        return results
    }

    @Test func furtherPagesComeBehindWithoutDoubles() {
        var results = shown()
        results.append(MoreResults(library: [card("3"), card("2")],
                                   online: [card("1"), card("3"), card("4", .missing), card("4", .missing), card("5")],
                                   next: SearchPages(library: 3, online: 3)))
        #expect(results.here.map(\.id) == ["1", "3", "5"])
        #expect(results.missing.map(\.id) == ["2", "4"])
        #expect(results.next == SearchPages(library: 3, online: 3))
    }

    @Test func catalogsThatBringNothingNewAreAtTheirEnd() {
        var results = shown()
        results.append(MoreResults(online: [card("1")], next: SearchPages(library: nil, online: 3)))
        #expect(results.next == nil)
    }

    @Test func aPartThatDidNotAnswerKeepsItsPage() {
        var results = shown()
        results.append(MoreResults(library: [card("3")], next: SearchPages(library: nil, online: 2)))
        #expect(results.next == SearchPages(library: nil, online: 2))
    }
}

struct RequestPollingTests {
    @Test func runsOnlyWhereItIsSeenAndSomethingMoves() {
        #expect(RequestPolling.runs(active: true, covered: false, running: 1))
        #expect(!RequestPolling.runs(active: false, covered: false, running: 1))
        #expect(!RequestPolling.runs(active: true, covered: true, running: 1))
        #expect(!RequestPolling.runs(active: true, covered: false, running: 0))
    }

    @Test(arguments: [TitleState.requested, .searching, .downloading(percent: 4)])
    func running(_ state: TitleState) {
        #expect(RequestPolling.isRunning(state))
    }

    @Test(arguments: [TitleState.available, .missing, .nowhere])
    func notRunning(_ state: TitleState) {
        #expect(!RequestPolling.isRunning(state))
    }

    @Test func failuresWaitLongerUpToALimit() {
        #expect(RequestPolling.pause(after: 0) == .seconds(10))
        #expect(RequestPolling.pause(after: 1) == .seconds(20))
        #expect(RequestPolling.pause(after: 3) == .seconds(80))
        #expect(RequestPolling.pause(after: 50) == .seconds(160))
    }

    @Test func oneAfterTheOtherAndSeldomTheOnesWaitingForApproval() {
        let titles = [card("a", .searching), card("w", .requested), card("b", .downloading(percent: 1))]
        var asked: [String: Int] = [:]
        var order: [String] = []
        for round in 0..<7 {
            guard let id = RequestPolling.next(titles, asked: asked, round: round) else { break }
            asked[id] = round
            order.append(id)
        }
        #expect(order == ["a", "b", "a", "b", "a", "w", "b"])
        #expect(RequestPolling.next([card("w", .requested)], asked: [:], round: 0) == "w")
        #expect(RequestPolling.next([card("x")], asked: [:], round: 0) == nil)
    }
}
