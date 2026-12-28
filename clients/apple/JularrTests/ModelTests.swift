import Foundation
import Testing
@testable import Jularr

struct TapRulesTests {
    static let states: [TitleState] = [.available, .missing, .requested, .searching, .downloading(percent: 42),
                                        .notInLanguage(language: "de", offered: ["en"]), .nowhere]

    @Test(arguments: states) func coverPlaysOnlyWhatIsThere(state: TitleState) {
        #expect(TapRules.action(for: .cover, state: state) == (state == .available ? .play : .details))
    }

    @Test(arguments: states) func textAlwaysOpensDetails(state: TitleState) {
        #expect(TapRules.action(for: .text, state: state) == .details)
    }
}

struct RingStateTests {
    @Test func turnsWhileThereIsNothingToFillWith() {
        #expect(RingState(.searching) == .turning)
        #expect(RingState(.downloading(percent: nil)) == .turning)
    }

    @Test func fillsWithThePercent() {
        #expect(RingState(.downloading(percent: 43)) == .filling(0.43))
    }

    @Test(arguments: [TitleState.available, .missing, .requested, .nowhere]) func noRingWhereNothingRuns(state: TitleState) {
        #expect(RingState(state) == nil)
    }
}

struct DemoCatalogTests {
    @Test func bundledDemoParses() throws {
        let catalog = try DemoSource().catalog()
        #expect(catalog.titles.count == 25)
        #expect(catalog.titles.first { $0.id == "kupferwald" }?.state == .downloading(percent: 64))
    }

    @Test func unknownStateIsRefused() {
        let json = """
        {"hero":"a","continueWatching":[],"requested":[],"topTen":[],"recentlyAdded":[],"related":[],
         "titles":[{"id":"a","title":"A","year":2000,"rating":1,"kind":"movie","state":"lost",
         "poster":"/a","backdrop":"/a","languages":[],"overview":""}]}
        """
        #expect(throws: CatalogError.unknownState("lost")) { try Catalog.parse(Data(json.utf8)) }
    }
}

struct TimeTextTests {
    @Test func minutesRoundUp() {
        #expect(TimeText.minutesLeft(seconds: 900) == 15)
        #expect(TimeText.minutesLeft(seconds: 901) == 16)
        #expect(TimeText.minutesLeft(seconds: 0) == 1)
    }

    @Test func clock() {
        #expect(TimeText.clock(seconds: 632) == "10:32")
        #expect(TimeText.clock(seconds: 3723) == "1:02:03")
    }
}
