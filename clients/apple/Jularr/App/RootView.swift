import SwiftUI

struct RootView: View {
    let launch: DemoLaunch

    var body: some View {
        if let screen = launch.screen, let model = try? AppModel(demo: DemoSource()) {
            DemoRootView(screen: screen, model: model)
        } else if let screen = ConnectDemo.requested(in: ProcessInfo.processInfo.arguments) {
            ConnectDemoView(screen: screen)
        } else {
            LiveConnectView()
        }
    }
}

private struct DemoRootView: View {
    let screen: DemoScreen
    @State var model: AppModel

    init(screen: DemoScreen, model: AppModel) {
        self.screen = screen
        let detail: String? = switch screen {
        case .series: "devil"
        case .film: "hailmary"
        case .filmMissing: "spiderman"
        case .filmSearching: "doomsday"
        case .filmLoading: "godzilla"
        case .filmNotGerman: "odyssee"
        case .filmNowhere: "frisco"
        default: nil
        }
        if let detail { model.path = [.details(detail)] }
        if screen == .requested { model.path = [.requested] }
        Self.prepare(model, for: screen)
        _model = State(initialValue: model)
    }

    /// The tab and what is on it for the screens of library, watchlist and search.
    private static func prepare(_ model: AppModel, for screen: DemoScreen) {
        let none = TitlePage(titles: [], hasMore: false)
        switch screen {
        case .library, .libraryFilter, .libraryFiltered, .libraryNothing, .libraryEmpty: model.tab = .library
        case .watchlist, .watchlistEmpty: model.tab = .watchlist
        case .search, .searchHits, .searchNothing: model.tab = .search
        default: break
        }
        switch screen {
        case .libraryFilter: model.showsFilter = true
        case .libraryFiltered:
            model.setLibraryFilter(LibraryFilter(kind: .series, language: LanguageChoice(code: "de", raw: ["de"]), seen: .unwatched))
        case .libraryNothing: model.setLibraryFilter(LibraryFilter(kind: .movie, genre: "Fantasy"))
        case .libraryEmpty: model.library.seed(none)
        case .watchlistEmpty: model.watchlist.seed(none)
        case .search: model.search.seed(recents: ["Frieren", "Dune"])
        case .searchHits: model.search.seed(query: "di", results: DemoSource().searchResults("di", kind: nil))
        case .searchNothing: model.search.seed(query: "qqq", results: SearchResults())
        default: break
        }
    }

    var body: some View {
        content
            .environment(model)
            .overlay(alignment: .topLeading) { ImageStatus() }
    }

    @ViewBuilder private var content: some View {
        switch screen {
        case .downloadParts: DownloadPartsDemo()
        case .player: player(.film)
        case .playerScrub: player(.film, scrubbing: true)
        case .playerNext: player(.nextEpisode)
        case .playerFailed: player(.failed)
        case .playerDisk: player(.waitingForDisk)
        case .playerSubtitles: player(.subtitles)
        case .playerTwoSubtitles: player(.twoSubtitles)
        default: MainTabs()
        }
    }

    @ViewBuilder private func player(_ scene: DemoPlayback.Scene, scrubbing: Bool = false) -> some View {
        if let title = model.title("devil") {
            PlayerView(title: title, playback: DemoPlayback(scene: scene), scrubbing: scrubbing)
        }
    }
}

struct MainTabs: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        TabView(selection: $model.tab) {
            Tab(Texts.start, systemImage: "house", value: AppTab.start) {
                stack(.start) { StartView() }
            }
            Tab(Texts.library, systemImage: "books.vertical", value: AppTab.library) {
                stack(.library) { LibraryView() }
            }
            Tab(Texts.watchlist, systemImage: "bookmark", value: AppTab.watchlist) {
                stack(.watchlist) { WatchlistView() }
            }
            Tab(value: AppTab.search, role: .search) {
                stack(.search) { SearchView() }
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .defaultAdaptableTabBarPlacement(.sidebar)
        .fullScreenCover(item: $model.playing) { request in
            let model = self.model
            PlayerView(title: request.title, assetID: request.assetID, playback: model.source.playback,
                       onClosed: { await model.playbackClosed(request.title.id) },
                       onUnauthorized: { model.onUnauthorized() })
        }
        .alert(model.notice ?? "", isPresented: Binding(get: { model.notice != nil }, set: { if !$0 { model.notice = nil } })) {
            Button(Texts.ok, role: .cancel) {}
        }
    }

    private func stack(_ tab: AppTab, @ViewBuilder _ root: () -> some View) -> some View {
        NavigationStack(path: Binding(get: { model.paths[tab] ?? [] }, set: { model.paths[tab] = $0 })) {
            root()
                .navigationDestination(for: Route.self) { route in
                    switch route {
                    case .details(let id): DetailsView(id: id)
                    case .requested: RequestedView()
                    }
                }
        }
    }
}
