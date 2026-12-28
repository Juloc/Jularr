import SwiftUI

/// Covers in as many columns as fit; the one grid of library, watchlist and search.
struct TitleGrid: View {
    let titles: [Title]
    let place: CoverPlace
    @Environment(AppModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass

    var body: some View {
        LazyVGrid(columns: Self.columns(sizeClass), alignment: .leading, spacing: 18) {
            ForEach(titles) { TitleCard(title: model.shown($0), place: place, width: nil) }
        }
        .padding(.horizontal, 20)
    }

    static func columns(_ sizeClass: UserInterfaceSizeClass?) -> [GridItem] {
        [GridItem(.adaptive(minimum: sizeClass == .regular ? 150 : 104), spacing: 12, alignment: .top)]
    }
}

/// The first load: the shape of the grid, without words.
struct GridPlaceholder: View {
    @Environment(\.horizontalSizeClass) private var sizeClass

    var body: some View {
        LazyVGrid(columns: TitleGrid.columns(sizeClass), spacing: 18) {
            ForEach(0..<12, id: \.self) { _ in Theme.cardShape.fill(.quaternary).aspectRatio(2 / 3, contentMode: .fit) }
        }
        .padding(.horizontal, 20)
        .accessibilityHidden(true)
    }
}

/// An empty or failed page, with at most one way out of it.
struct EmptyPage: View {
    let text: String
    let image: String
    var action: String?
    var perform: () -> Void = {}

    var body: some View {
        ContentUnavailableView {
            Label(text, systemImage: image)
        } actions: {
            if let action {
                Button(action, action: perform)
                    .buttonStyle(.glass)
                    .controlSize(.large)
            }
        }
        .padding(.top, 48)
        .frame(maxWidth: .infinity)
    }
}

/// A paged grid under its own header, with loading, empty and unreachable, and pull to refresh.
struct TitleListPage<Header: View, Empty: View>: View {
    let list: TitleList
    let titles: [Title]
    let unreachable: String
    let place: CoverPlace
    @ViewBuilder var header: Header
    @ViewBuilder var empty: Empty
    @Environment(AppModel.self) private var model

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 16) {
                header
                if !list.hasLoaded {
                    GridPlaceholder()
                } else if titles.isEmpty && !list.hasMore {
                    if let failure = list.failure {
                        EmptyPage(text: failure == .forbidden ? Texts.notAllowed : unreachable, image: "wifi.exclamationmark",
                                  action: Texts.tryAgain) { Task { await list.reload() } }
                    } else {
                        empty
                    }
                } else {
                    if list.failure != nil {
                        Label(Texts.stale, systemImage: "wifi.slash")
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 20)
                    }
                    TitleGrid(titles: titles, place: place)
                    if list.hasMore {
                        GridEnd(failed: list.moreFailed, turn: list.turn) { await list.loadMore() }
                    }
                }
            }
            .padding(.vertical, 12)
        }
        .refreshable { await list.reload() }
        .task { await list.loadIfNeeded() }
        .task(id: titles.map(\.id)) { model.learn(about: titles) }
    }
}

/// The end of a paged grid. Reaching it asks for the next page; after a failure it waits for a tap.
struct GridEnd: View {
    let failed: Bool
    /// Changes with every page that arrived.
    let turn: Int
    let load: @MainActor () async -> Void

    var body: some View {
        Group {
            if failed {
                Button(Texts.tryAgain) { Task { await load() } }
                    .buttonStyle(.glass)
            } else {
                ProgressView()
                    .task(id: turn) { await load() }
            }
        }
        .frame(maxWidth: .infinity)
    }
}

/// All, films, series or anime.
struct KindPicker: View {
    @Binding var kind: TitleKind?

    var body: some View {
        Picker(Texts.filter, selection: $kind) {
            Text(Texts.all).tag(TitleKind?.none)
            Text(Texts.movies).tag(TitleKind?.some(.movie))
            Text(Texts.series).tag(TitleKind?.some(.series))
            Text(Texts.anime).tag(TitleKind?.some(.anime))
        }
        .pickerStyle(.segmented)
        .frame(maxWidth: 520)
        .padding(.horizontal, 20)
    }
}
