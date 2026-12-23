import Foundation
import Testing
@testable import Jularr

private func card(_ id: String = "5", movie: Bool = false, state: TitleState = .available, here: Int? = nil,
                  total: Int = 12) -> Title {
    var title = Title(id: id, name: "A", kind: movie ? .movie : .series, isMovie: movie, state: state)
    if let here { title.episodes = EpisodeCount(here: here, total: total) }
    return title
}

private func tag(_ title: Title, _ place: CoverPlace) -> CoverTag? {
    CoverMarks.marks(for: title, at: place).tag
}

struct CoverMarksTests {
    @Test(arguments: [CoverPlace.search, .favorites, .topTen, .discover, .related, .person])
    func whereATitleCanBeMissing(place: CoverPlace) {
        #expect(tag(card(movie: true), place) == .available)
        #expect(tag(card(here: 12), place) == .available)
        #expect(tag(card(here: 6), place) == .episodes(here: 6, total: 12))
        #expect(tag(card(movie: true, state: .missing), place) == nil)
    }

    @Test func theLibraryOnlySaysWhatIsPartlyThere() {
        #expect(tag(card(movie: true), .library) == nil)
        #expect(tag(card(here: 12), .library) == nil)
        #expect(tag(card(here: 6), .library) == .episodes(here: 6, total: 12))
    }

    @Test(arguments: [CoverPlace.continueWatching, .requested, .favoriteRequests])
    func noTag(place: CoverPlace) {
        #expect(tag(card(here: 6), place) == nil)
    }

    @Test func aSeriesWithoutNumbersClaimsNothing() {
        #expect(tag(card(), .discover) == nil)
        #expect(tag(card(here: 0, total: 0), .discover) == nil)
    }

    @Test func everyCoverHasAHeartButThoseOfTheFavorites() {
        #expect(CoverMarks.marks(for: card(), at: .continueWatching).heart)
        #expect(CoverMarks.marks(for: card(), at: .search).heart)
        #expect(!CoverMarks.marks(for: card(), at: .favorites).heart)
        #expect(!CoverMarks.marks(for: card(), at: .favoriteRequests).heart)
    }
}

/// Availability state, available and monitored units, and what a card makes of them.
private let countCases: [(Int, Int?, Int?, EpisodeCount?)] = [
    (2, 6, 12, EpisodeCount(here: 6, total: 12)),
    (1, 12, 12, EpisodeCount(here: 12, total: 12)),
    (2, 12, 12, EpisodeCount(here: 0, total: 0)),
    (9, nil, nil, EpisodeCount(here: 0, total: 0)),
    (1, nil, nil, nil),
    (3, 0, 0, nil)
]

struct PartialMappingTests {
    @Test(arguments: countCases)
    func episodes(state: Int, available: Int?, monitored: Int?, count: EpisodeCount?) {
        #expect(ServerMapping.episodes(availability: state, available: available, monitored: monitored) == count)
    }

    @Test func aPartialSeriesCardIsThereButNotComplete() throws {
        let json = #"{"id":5,"mediaTypeId":2,"title":"A","availabilityStateId":2,"availableUnits":6,"monitoredUnits":12}"#
        let answer = try APIDate.decoder().decode(DTO.WorkCard.self, from: Data(json.utf8))
        let title = try #require(ServerMapping(origin: testOrigin).card(answer))
        #expect(title.state == .available)
        #expect(tag(title, .search) == .episodes(here: 6, total: 12))
    }
}

/// The stub's answers are shared, so these run one after another.
extension ServerStubTests {
    @MainActor @Test func theAvailabilityAnswerFillsNumbersAndHearts() async {
        let client = ServerStub.client([
            "/api/v1/library/availability": .init(body: """
            [{"id":5,"availabilityStateId":2,"availableUnits":6,"monitoredUnits":12,"isWatchlisted":true}]
            """)
        ])
        let model = AppModel(source: ServerTitleSource(client: client))
        let series = card()
        let film = card("6", movie: true)
        await model.learn(about: [series, film])?.value
        #expect(model.counted(series).episodes == EpisodeCount(here: 6, total: 12))
        #expect(model.favorite(of: series) == true)
        #expect(model.favorite(of: film) == nil)
        let sent = ServerStub.sent.withLock { $0 }
        #expect(sent.count == 1)
        #expect(sent.first?.url.hasSuffix("workIds=5&workIds=6") == true)
    }

    @MainActor @Test func withoutTheFieldATapOnAnUnknownHeartNeverRemoves() async {
        let client = ServerStub.client([
            "/api/v1/library/availability": .init(body: """
            [{"id":5,"availabilityStateId":1,"availableUnits":12,"monitoredUnits":12}]
            """),
            "/api/v1/works/5": .init(body: #"{"id":5,"mediaTypeId":2,"canonicalTitle":"A","isWatchlisted":true}"#)
        ])
        let model = AppModel(source: ServerTitleSource(client: client))
        let series = card()
        await model.learn(about: [series])?.value
        #expect(model.favorite(of: series) == nil)
        await model.toggleWatchlist(series)
        #expect(model.favorite(of: series) == true)
        let sent = ServerStub.sent.withLock { $0 }
        #expect(!sent.contains { $0.method == "PUT" })
    }
}
