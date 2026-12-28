import SwiftUI

struct RootView: View {
    let launch: DemoLaunch

    /// The demo's choices start empty every time and never touch the real ones.
    private static let demoDefaults: UserDefaults = {
        let name = "de.juloc.jularr.demo"
        let defaults = UserDefaults(suiteName: name) ?? .standard
        defaults.removePersistentDomain(forName: name)
        return defaults
    }()

    var body: some View {
        content
            .modifier(Look(forced: launch.appearance))
            .defaultAppStorage(launch.screen == nil ? .standard : Self.demoDefaults)
            .background {
                if let width = launch.width { NarrowWindow(width: width) }
            }
    }

    @ViewBuilder private var content: some View {
        if let screen = launch.screen, let model = try? AppModel(demo: DemoSource(trouble: screen.trouble)) {
            DemoRootView(screen: screen, model: model)
        } else if let screen = ConnectDemo.requested(in: ProcessInfo.processInfo.arguments) {
            ConnectDemoView(screen: screen)
        } else {
            LiveConnectView()
        }
    }
}

/// XCUITest cannot resize an iPad window, so for the picture tests the app narrows its own: the window gets the
/// width and the compact size class of split screen, and the rest of the screen stays empty.
private struct NarrowWindow: UIViewRepresentable {
    let width: CGFloat

    func makeUIView(context: Context) -> Probe { Probe(width: width) }

    func updateUIView(_ view: Probe, context: Context) {}

    final class Probe: UIView {
        private let width: CGFloat

        init(width: CGFloat) {
            self.width = width
            super.init(frame: .zero)
            isUserInteractionEnabled = false
        }

        @available(*, unavailable)
        required init?(coder: NSCoder) { fatalError() }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            narrow()
        }

        /// Also after a turn of the device, which gives the window the screen's size again.
        override func layoutSubviews() {
            super.layoutSubviews()
            narrow()
        }

        private func narrow() {
            guard let window, let scene = window.windowScene else { return }
            window.traitOverrides.horizontalSizeClass = .compact
            let height = scene.effectiveGeometry.coordinateSpace.bounds.height
            let frame = CGRect(x: 0, y: 0, width: width, height: height)
            if window.frame != frame { window.frame = frame }
        }
    }
}

private struct DemoRootView: View {
    let screen: DemoScreen
    @State var model: AppModel
    /// A signed-in account, so the account menu and the settings have one.
    @State private var connect = ConnectDemo.connected.makeModel()

    init(screen: DemoScreen, model: AppModel) {
        self.screen = screen
        let detail: String? = switch screen {
        case .series: "nudelladen"
        case .film: "umlaufbahn"
        case .filmMissing: "tarnbucht"
        case .filmSearching: "letztefaehre"
        case .filmLoading: "kupferwald"
        case .filmNotGerman: "morgenwind"
        case .filmNowhere: "wachturm"
        default: nil
        }
        if let detail { model.path = [.details(detail)] }
        if screen == .requested { model.path = [.requested] }
        if let person = screen.person { model.path = [.person(person)] }
        if let settings = screen.settingsPath {
            model.settingsPath = settings
            model.showsSettings = true
        }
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
        case .search: model.search.seed(recents: ["Varnholm", "Nudelladen"])
        case .searchHits: model.search.seed(query: "ar", results: DemoSource().searchResults("ar", kind: nil))
        case .searchNothing: model.search.seed(query: "qqq", results: SearchResults())
        default: break
        }
    }

    var body: some View {
        content
            .environment(model)
            .environment(connect)
            .environment(\.showsLoadCount, true)
            .overlay(alignment: .topLeading) { ImageStatus() }
    }

    @ViewBuilder private var content: some View {
        switch screen {
        case .player: player(.episode)
        case .playerScrub: player(.episode, scrubbing: true)
        case .playerPreparing: player(.preparing)
        case .playerReloading: player(.episode, rebuffering: true)
        case .playerNext: player(.nextEpisode)
        case .playerFailed: player(.failed)
        case .playerDisk: player(.waitingForDisk)
        case .playerSubtitles: player(.subtitles)
        case .playerTwoSubtitles: player(.twoSubtitles)
        case .playerHiding: player(.hiding)
        default: MainTabs()
        }
    }

    @ViewBuilder private func player(_ scene: DemoPlayback.Scene, scrubbing: Bool = false,
                                     rebuffering: Bool = false) -> some View {
        if let title = model.title("nudelladen") {
            PlayerView(title: title, playback: DemoPlayback(scene: scene), scrubbing: scrubbing, rebuffering: rebuffering)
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
            Tab(Texts.watchlist, systemImage: "heart", value: AppTab.watchlist) {
                stack(.watchlist) { WatchlistView() }
            }
            Tab(value: AppTab.search, role: .search) {
                stack(.search) { SearchView() }
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .defaultAdaptableTabBarPlacement(.sidebar)
        .modifier(FollowRequests())
        .fullScreenCover(item: $model.playing) { request in
            let model = self.model
            PlayerView(title: request.title, assetID: request.assetID, playback: model.source.playback,
                       onClosed: { await model.playbackClosed(request.title.id) },
                       onUnauthorized: { model.onUnauthorized() })
        }
        .sheet(isPresented: $model.showsSettings, onDismiss: {
            model.settingsPath = []
            let model = self.model
            Task { await model.loadViewerLanguages() }
        }) { SettingsView() }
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
                    case .person(let person): PersonView(person: person)
                    }
                }
        }
    }
}

/// The one loop that keeps running requests up to date, on every page. On its own, so a new percent does not redo the tabs.
private struct FollowRequests: ViewModifier {
    @Environment(AppModel.self) private var model
    @Environment(\.scenePhase) private var scenePhase

    func body(content: Content) -> some View {
        let follows = model.followsRequests(active: scenePhase == .active)
        content.task(id: follows) {
            if follows { await model.followRequests() }
        }
    }
}
