import Testing
@testable import Jularr

struct LanguageCodeTests {
    @Test(arguments: [
        ("ind", "id"), ("may", "ms"), ("msa", "ms"), ("gre", "el"), ("ell", "el"), ("rum", "ro"), ("jpn", "ja"), ("tha", "th"),
        ("vie", "vi"), ("heb", "he"), ("HUN", "hu"), ("hrv", "hr"), ("slv", "sl"), ("pt-BR", "pt"), ("zh-Hant", "zh"),
        ("haw", "haw"), ("und", ""), ("mul", ""), ("zxx", ""), ("mis", ""), ("", "")
    ])
    func code(value: String, code: String) {
        #expect(Language.code(value) == code)
    }

    @Test(arguments: [
        ("pt_BR", "pt-br"), ("es-MX", "es-mx"), ("zh-Hant-TW", "zh-tw"), ("zh-Hant", "zh"), ("de-AT", "de"), ("eng", "en")
    ])
    func tag(value: String, tag: String) {
        #expect(Language.tag(value) == tag)
    }

    @Test(arguments: [
        ("ind", "🇮🇩"), ("en", "🇬🇧"), ("en-US", "🇺🇸"), ("may", "🇲🇾"), ("gre", "🇬🇷"), ("rum", "🇷🇴"), ("jpn", "🇯🇵"), ("pt-BR", "🇧🇷"),
        ("por", "🇵🇹"), ("haw", "HAW"), ("fa", "FA"), ("und", "")
    ])
    func flag(value: String, flag: String) {
        #expect(Flags.text([value]) == flag)
    }

    @Test func theLineComparesTheBareLanguageAndShowsTheFilesRegion() {
        #expect(Flags.line(audio: ["pt-br"], subtitles: ["id"], viewer: ["pt", "id"]) == "🇧🇷 🇮🇩 CC")
    }

    @Test func aNameIsNeverDoubled() {
        #expect(Flags.named("id", "Indonesisch") == "🇮🇩 Indonesisch")
        #expect(Flags.named("fa", "Persisch") == "FA Persisch")
        #expect(Flags.named("qaa", "QAA") == "QAA")
    }

    @Test func noLanguageIsNoChoiceAndNoViewerLanguage() {
        #expect(LanguageChoice.group(["und", "ind"]).map(\.code) == ["id"])
        var preferences = PlaybackPreferences()
        preferences.audioLanguage = "und"
        #expect(preferences.viewerLanguages(app: "de") == ["de"])
    }
}

/// Has no request until one is asked for, and writes down what reaches it.
private actor Heard {
    var request: RequestState?
    var calls: [String] = []

    init(_ request: RequestState?) { self.request = request }

    func ask() {
        calls.append("request")
        request = RequestState(id: 7, kind: .searching)
    }

    func add(_ call: String) { calls.append(call) }
}

private struct HearingSource: TitleSource {
    let heard: Heard
    let demo = DemoSource()
    var playback: any PlaybackSource { demo.playback }
    var settings: any SettingsSource { demo.settings }

    func request(_ id: String) async throws { await heard.ask() }
    func requestState(_ id: String) async throws -> RequestState? { await heard.request }
    func changeLanguage(request: Int64, to language: String) async throws { await heard.add("language \(request) \(language)") }
    func keepSearching(request: Int64) async throws { await heard.add("keep \(request)") }
    func withdraw(request: Int64) async throws {}

    func remembered() async -> StartData? { nil }
    func remember(_ data: StartData) async {}
    func start() -> AsyncStream<StartPart> { demo.start() }
    func details(_ id: String) -> AsyncStream<DetailsPart> { demo.details(id) }
    func isWatchlisted(_ id: String) async throws -> Bool { false }
    func setWatchlisted(_ id: String, _ watchlisted: Bool) async throws {}
    func removeFromContinue(_ id: String) async throws {}
    func personWorks(_ id: String, page: Int) async throws -> TitlePage { try await demo.personWorks(id, page: page) }
    func library(_ filter: LibraryFilter, page: Int) async throws -> TitlePage { try await demo.library(filter, page: page) }
    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions { try await demo.libraryOptions(kind) }
    func watchlist(page: Int) async throws -> TitlePage { try await demo.watchlist(page: page) }
    func suggestions(_ text: String, kind: TitleKind?) async throws -> [Title] { [] }
    func search(_ text: String, kind: TitleKind?) -> AsyncThrowingStream<SearchResults, any Error> { AsyncThrowingStream { $0.finish() } }
}

@MainActor
struct ChosenLanguageTests {
    private let title = Title(id: "1", name: "A", kind: .movie, isMovie: true,
                              state: .notInLanguage(language: "de", offered: ["ja"]))

    @Test func reachesTheSourceWhenNoRequestIsKnown() async {
        let heard = Heard(nil)
        await AppModel(source: HearingSource(heard: heard)).chooseLanguage("ja", for: title)
        #expect(await heard.calls == ["request", "language 7 ja"])
    }

    @Test func takesTheRunningRequestTheServerHas() async {
        let heard = Heard(RequestState(id: 3, kind: .notFound))
        let model = AppModel(source: HearingSource(heard: heard))
        await model.chooseLanguage("ja", for: title)
        await model.notify(title)
        #expect(await heard.calls == ["language 3 ja", "keep 3"])
    }
}
