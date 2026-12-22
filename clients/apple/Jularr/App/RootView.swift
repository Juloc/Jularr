import SwiftUI

struct RootView: View {
    let launch: DemoLaunch

    var body: some View {
        if let screen = launch.screen, let catalog = try? DemoSource().catalog() {
            DemoRootView(screen: screen, model: AppModel(catalog: catalog))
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
        case .playerA: PlayerAView(title: model.title("devil"))
        case .playerB: PlayerBView(title: model.title("devil"), scrubbing: false)
        case .playerScrub: PlayerBView(title: model.title("devil"), scrubbing: true)
        default: MainTabs()
        }
    }
}

struct MainTabs: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        TabView {
            Tab(Texts.start, systemImage: "house") {
                NavigationStack(path: $model.path) {
                    StartView()
                        .navigationDestination(for: Route.self) { route in
                            switch route {
                            case .details(let id): DetailsView(id: id)
                            case .requested: RequestedView()
                            }
                        }
                }
            }
            Tab(Texts.library, systemImage: "books.vertical") {
                Placeholder(title: Texts.library, image: "books.vertical")
            }
            Tab(Texts.watchlist, systemImage: "bookmark") {
                Placeholder(title: Texts.watchlist, image: "bookmark")
            }
            Tab(role: .search) {
                Placeholder(title: Texts.search, image: "magnifyingglass")
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .defaultAdaptableTabBarPlacement(.sidebar)
        .fullScreenCover(item: $model.playing) { title in
            PlayerAView(title: title)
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
