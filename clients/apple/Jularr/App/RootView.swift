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
        _model = State(initialValue: model)
    }

    var body: some View {
        content
            .environment(model)
            .overlay(alignment: .topLeading) { ImageStatus() }
    }

    @ViewBuilder private var content: some View {
        switch screen {
        case .downloadParts: DownloadPartsDemo()
        case .player: player(scrubbing: false)
        case .playerScrub: player(scrubbing: true)
        default: MainTabs()
        }
    }

    @ViewBuilder private func player(scrubbing: Bool) -> some View {
        if let title = model.title("devil") { PlayerView(title: title, scrubbing: scrubbing) }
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
                Placeholder(title: Texts.watchlist, image: "bookmark")
            }
            Tab(value: AppTab.search, role: .search) {
                Placeholder(title: Texts.search, image: "magnifyingglass")
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .defaultAdaptableTabBarPlacement(.sidebar)
        .fullScreenCover(item: $model.playing) { title in
            PlayerView(title: title, scrubbing: false)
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

private struct Placeholder: View {
    let title: String
    let image: String

    var body: some View {
        NavigationStack {
            ContentUnavailableView(title, systemImage: image, description: Text(Texts.comingSoon))
                .navigationTitle(title)
        }
    }
}
