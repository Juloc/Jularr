import Foundation
import Testing
@testable import Jularr

private let mapping = ServerMapping(origin: testOrigin)

private func decode<Value: Decodable>(_ type: Value.Type, _ json: String) throws -> Value {
    try APIDate.decoder().decode(type, from: Data(json.utf8))
}

struct StateMappingTests {
    @Test(arguments: [
        (1, TitleState.available), (2, .available), (3, .missing), (4, .downloading(percent: nil)), (5, .searching),
        (6, .requested), (7, .available), (8, .available), (9, .available), (10, .available), (11, .available), (12, .missing)
    ])
    func availability(id: Int, state: TitleState) {
        #expect(ServerMapping.state(availability: id, units: 0) == state)
    }

    @Test func filesWinOverAvailability() {
        #expect(ServerMapping.state(availability: 5, units: 1) == .available)
    }

    @Test(arguments: [(1, TitleState.missing), (2, .requested), (3, .available)])
    func mediaState(id: Int, state: TitleState) {
        #expect(ServerMapping.state(mediaState: id) == state)
    }

    @Test(arguments: [
        (1, [String](), TitleState.requested), (2, [], .searching), (3, [], .downloading(percent: 42)), (4, [], .available),
        (5, [], .nowhere), (5, ["ger"], .nowhere), (5, ["eng", "ger", "jpn"], .notInLanguage(language: "de", offered: ["en", "ja"]))
    ])
    func requestState(id: Int, found: [String], state: TitleState) {
        let answer = DTO.RequestState(id: 1, requestStateTypeId: id, progressPercent: 42, searchLanguage: "de", foundLanguages: found)
        #expect(ServerMapping.request(answer)?.titleState == state)
    }

    @Test func rejectedAndUnknownRequestsSayNothing() {
        #expect(RequestState(kind: .rejected).titleState == nil)
        let unknown = DTO.RequestState(id: 1, requestStateTypeId: 99, progressPercent: nil, searchLanguage: nil, foundLanguages: nil)
        #expect(ServerMapping.request(unknown) == nil)
    }

    @Test(arguments: [
        (true as Bool?, false, TitleState.available), (nil, false, .missing), (false, false, .missing), (false, true, .requested)
    ])
    func pageWithoutRequest(files: Bool?, requested: Bool, state: TitleState) {
        #expect(page(files: files, guess: false, requested: requested).state == state)
    }

    @Test func pageFollowsTheRequestUntilFilesAreThere() {
        var data = page(files: nil, guess: true, requested: false)
        #expect(data.state == .available)
        data.request = RequestState(id: 3, kind: .searching)
        #expect(data.state == .searching)
        data.editions = [Edition(audio: ["de"], subtitles: [])]
        #expect(data.state == .available)
    }

    private func page(files: Bool?, guess: Bool, requested: Bool) -> DetailsData {
        let title = Title(id: "1", name: "A", kind: .movie, isMovie: true, state: .missing)
        var data = DetailsData(head: WorkHead(title: title, seemsAvailable: guess, isRequestable: true, isRequested: requested))
        if let files { data.editions = files ? [Edition(audio: [], subtitles: [])] : [] }
        return data
    }
}

struct MissingFieldTests {
    @Test func aBareCardInventsNothing() throws {
        let card = try decode(DTO.WorkCard.self, #"{"id":5,"mediaTypeId":1,"title":"A"}"#)
        let title = try #require(mapping.card(card))
        #expect(title.year == nil)
        #expect(title.rating == nil)
        #expect(title.posterURL == nil)
        #expect(title.watchlisted == nil)
        #expect(title.languages.isEmpty)
        #expect(title.state == .missing)
    }

    @Test func zeroIsUnknown() throws {
        let card = try decode(DTO.WorkCard.self, #"{"id":5,"mediaTypeId":2,"mediaSubtypeId":1,"title":"A","releaseYear":0,"rating":0}"#)
        let title = try #require(mapping.card(card))
        #expect(title.year == nil && title.rating == nil)
        #expect(title.kind == .anime && !title.isMovie)
    }

    @Test func otherMediaAreLeftOut() throws {
        let card = try decode(DTO.WorkCard.self, #"{"id":5,"mediaTypeId":3,"title":"Book"}"#)
        #expect(mapping.card(card) == nil)
    }
}

struct ProgressMappingTests {
    @Test func continueCard() throws {
        let item = try decode(DTO.Continue.self, """
        {"workId":7,"mediaAssetId":9,"mediaAssetTypeId":1,"mediaTypeId":2,"title":"A","posterUrl":"/api/v1/covers/7/poster?v=1",
         "unitNumber":4,"parentUnitNumber":2,"positionMs":60000,"durationMs":240000}
        """)
        let title = try #require(mapping.card(item))
        #expect(title.resume == Resume(label: "S2 E4", secondsLeft: 180, progress: 0.25))
        #expect(title.posterURL?.absoluteString == "https://jularr.example.com/api/v1/covers/7/poster?v=1")
        #expect(title.backdropURL == nil)
        #expect(title.guessedBackdropURL?.absoluteString == "https://jularr.example.com/api/v1/covers/7/backdrop-500")
    }

    @Test func continueWithoutDurationHasNoProgress() throws {
        let item = try decode(DTO.Continue.self, #"{"workId":7,"mediaAssetId":9,"mediaAssetTypeId":1,"mediaTypeId":1,"title":"A","positionMs":5}"#)
        #expect(mapping.resume(item) == Resume(label: "", secondsLeft: nil, progress: nil))
    }

    @Test(arguments: [
        (#""resumePositionMs":500,"durationMs":1000,"isCompleted":false"#, 0.5 as Double?),
        (#""isCompleted":true"#, 1), (#""resumePositionMs":500,"isCompleted":false"#, nil), (#""isCompleted":false"#, nil)
    ])
    func episode(fields: String, progress: Double?) throws {
        let episode = try decode(DTO.Episode.self, #"{"id":1,"seasonNumber":1,"number":2,\#(fields)}"#)
        let mapped = mapping.episode(episode)
        #expect(mapped.progress == progress)
        #expect(mapped.name == nil && mapped.minutes == nil && !mapped.isPlayable)
    }
}

/// The stub's answers are shared, so these run one after another.
extension ServerStubTests {
    @Test func aFailingRowKeepsTheOthers() async {
        let client = ServerStub.client([
            "/api/v1/library": .init(body: #"{"items":[{"id":1,"mediaTypeId":1,"title":"A","availableUnits":1}],"page":1,"pageSize":48}"#),
            "/api/v1/continue": .init(status: 500),
            "/api/v1/requests": .init(body: #"{"items":[],"page":1,"pageSize":25}"#),
            "/api/v1/discover/taste": .init(status: 500),
            "/api/v1/tv/home": .init(body: #"[{"kind":"recent","title":"Neu"},{"kind":"unknown","title":"?"}]"#),
            "/api/v1/discover/scopes": .init(body: "[]")
        ])
        var data = StartData()
        var failed: [StartSource] = []
        for await part in ServerTitleSource(client: client).start() {
            if case .failed(let source, _) = part { failed.append(source) }
            data.apply(part)
        }
        #expect(Set(failed.map { "\($0)" }) == ["continueWatching", "taste"])
        #expect(StartRows.build(data).map(\.id) == ["recent"])
    }
}

/// Every test that uses the shared stub lives in this suite.
@Suite(.serialized)
struct ServerStubTests {}
