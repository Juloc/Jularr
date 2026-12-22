import Foundation
import Testing
@testable import Jularr

struct TapRulesTests {
    static let states: [TitleState] = [.available, .missing, .searching, .downloading(percent: 42), .notGerman, .nowhere]

    @Test(arguments: states) func coverPlaysOnlyWhatIsThere(state: TitleState) {
        #expect(TapRules.action(for: .cover, state: state) == (state == .available ? .play : .details))
    }

    @Test(arguments: states) func textAlwaysOpensDetails(state: TitleState) {
        #expect(TapRules.action(for: .text, state: state) == .details)
    }
}

struct DemoCatalogTests {
    @Test func bundledDemoParses() throws {
        let catalog = try DemoSource().catalog()
        #expect(catalog.titles.count == 25)
        #expect(catalog.titles.first { $0.id == "godzilla" }?.state == .downloading(percent: 42))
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
    @Test func remainingRoundsUp() {
        #expect(TimeText.remaining(seconds: 900) == "Noch 15 Min.")
        #expect(TimeText.remaining(seconds: 901) == "Noch 16 Min.")
        #expect(TimeText.remaining(seconds: 0) == "Noch 1 Min.")
        #expect(TimeText.resumeLine(label: "S2 F4", seconds: 60) == "S2 F4 · Noch 1 Min.")
        #expect(TimeText.resumeLine(label: "", seconds: 60) == "Noch 1 Min.")
    }

    @Test func clock() {
        #expect(TimeText.clock(seconds: 632) == "10:32")
        #expect(TimeText.clock(seconds: 3723) == "1:02:03")
    }
}
