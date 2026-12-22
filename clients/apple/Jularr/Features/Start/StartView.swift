import SwiftUI

struct StartView: View {
    @Environment(AppModel.self) private var model
    @Environment(ConnectModel.self) private var connect: ConnectModel?
    @Environment(\.horizontalSizeClass) private var sizeClass
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        content
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) { filterMenu }
                if let connect, let account = connect.openAccount {
                    ToolbarItem(placement: .topBarTrailing) { AccountMenu(connect: connect, account: account) }
                }
            }
            .task { await model.loadIfNeeded() }
            .onChange(of: scenePhase) {
                if scenePhase == .active { Task { await model.refreshIfStale() } }
            }
    }

    @ViewBuilder private var content: some View {
        let rows = model.rows
        if !rows.isEmpty {
            page(rows)
        } else if !model.hasLoaded {
            placeholder
        } else if let failure = model.failure {
            unavailable(failure == .forbidden ? Texts.notAllowed : Texts.unreachable, image: "wifi.exclamationmark")
        } else {
            unavailable(Texts.nothingThere, image: "books.vertical")
        }
    }

    private func page(_ rows: [StartRow]) -> some View {
        let hero = model.hero
        return ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                if let hero { self.hero(hero) }
                if model.failure != nil {
                    Label(Texts.stale, systemImage: "wifi.slash")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 20)
                }
                ForEach(rows) { shelf($0) }
            }
            .padding(.bottom, 24)
        }
        .refreshable { await model.reload() }
        .ignoresSafeArea(edges: .top)
        .background { PageBackdrop(url: hero?.backdropURL, runsOut: true) }
    }

    private var filterMenu: some View {
        @Bindable var model = model
        return Menu {
            Picker(Texts.filter, selection: $model.filter) {
                Text(Texts.all).tag(TitleKind?.none)
                Text(Texts.movies).tag(TitleKind?.some(.movie))
                Text(Texts.series).tag(TitleKind?.some(.series))
                Text(Texts.anime).tag(TitleKind?.some(.anime))
            }
        } label: {
            Label(Texts.filter, systemImage: "line.3.horizontal.decrease")
        }
    }

    /// The first load: the shape of the page, without words.
    private var placeholder: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                Theme.cardShape.fill(.quaternary).frame(height: heroHeight * 0.7).padding(.horizontal, 20)
                ForEach(0..<2, id: \.self) { _ in
                    VStack(alignment: .leading, spacing: 10) {
                        Text(verbatim: "Placeholder row").font(.title3.bold())
                        HStack(spacing: 12) {
                            ForEach(0..<6, id: \.self) { _ in
                                Theme.cardShape.fill(.quaternary).frame(width: posterWidth, height: posterWidth * 1.5)
                            }
                        }
                    }
                    .padding(.horizontal, 20)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .redacted(reason: .placeholder)
        }
        .scrollDisabled(true)
        .accessibilityHidden(true)
    }

    private func unavailable(_ text: String, image: String) -> some View {
        ContentUnavailableView {
            Label(text, systemImage: image)
        } actions: {
            Button(Texts.tryAgain) { Task { await model.reload() } }
                .buttonStyle(.glass)
                .controlSize(.large)
        }
    }

    private var wide: Bool { sizeClass == .regular }

    private var heroHeight: CGFloat { wide ? 540 : 500 }

    private var posterWidth: CGFloat { wide ? 150 : 122 }

    private func hero(_ title: Title) -> some View {
        let page = model.details[title.id]
        return HeroPicture(url: title.backdropURL ?? title.posterURL, height: heroHeight) {
            VStack(alignment: .leading, spacing: 10) {
                Button { model.tap(.text, on: title) } label: {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(title.name).font(.largeTitle.bold())
                        Text(title.factsLine(seasons: page?.seasonCount, runtimeMinutes: page?.head?.runtimeMinutes))
                            .font(.subheadline).foregroundStyle(.primary.opacity(0.85))
                        if wide, let overview = title.overview {
                            Text(overview).lineLimit(3).frame(maxWidth: 520, alignment: .leading)
                        }
                    }
                    .multilineTextAlignment(.leading)
                }
                .buttonStyle(.plain)
                HStack(spacing: 10) {
                    Button {
                        if title.state == .available { model.play(title) } else { model.tap(.text, on: title) }
                    } label: {
                        Label(title.state == .available ? Texts.play : Texts.details,
                              systemImage: title.state == .available ? "play.fill" : "info.circle")
                            .foregroundStyle(Theme.onAccent)
                            .frame(maxWidth: wide ? nil : .infinity)
                    }
                    .buttonStyle(.glassProminent)
                    Button { Task { await model.toggleWatchlist(title) } } label: {
                        Label(title.watchlisted == true ? Texts.remembered : Texts.remember,
                              systemImage: title.watchlisted == true ? "bookmark.fill" : "bookmark")
                            .frame(maxWidth: wide ? nil : .infinity)
                    }
                    .buttonStyle(.glass)
                }
                .controlSize(.large)
            }
        }
    }

    @ViewBuilder
    private func shelf(_ row: StartRow) -> some View {
        Shelf(heading: heading(row.title), more: row.title == .requested ? .requested : nil) {
            switch row.style {
            case .wide:
                ForEach(row.cards) {
                    TitleCard(title: $0, format: .wide, width: wide ? 280 : 236, inContinueWatching: true)
                }
            case .poster:
                ForEach(row.cards) { TitleCard(title: $0, width: posterWidth) }
            case .ranked:
                ForEach(Array(row.cards.enumerated()), id: \.element.id) { index, title in
                    HStack(alignment: .top, spacing: 0) {
                        Text(verbatim: "\(index + 1)")
                            .font(.system(size: 110, weight: .heavy, design: .rounded))
                            .foregroundStyle(.tertiary)
                            .frame(height: wide ? 225 : 183, alignment: .bottom)
                            .accessibilityHidden(true)
                        TitleCard(title: title, width: posterWidth)
                    }
                }
            }
        }
    }

    private func heading(_ title: RowTitle) -> String {
        switch title {
        case .server(let text): text
        case .continueWatching: Texts.continueWatching
        case .requested: Texts.requested
        case .topTen: Texts.topTen
        case .forYou: Texts.forYou
        case .recent: Texts.recent
        case .series: Texts.seriesRow
        case .movies: Texts.moviesRow
        case .feed(let type, let isMovie, let isAnime): Texts.feed(type: type, isMovie: isMovie, isAnime: isAnime)
        }
    }
}

private struct AccountMenu: View {
    let connect: ConnectModel
    let account: Account

    var body: some View {
        Menu {
            Section(account.name) {
                Button { connect.switchAccount() } label: {
                    Label(Texts.switchAccount, systemImage: "arrow.left.arrow.right")
                }
                Button(role: .destructive) { connect.askSignOut = account } label: {
                    Label(Texts.signOut, systemImage: "rectangle.portrait.and.arrow.right")
                }
            }
        } label: {
            Label(Texts.account, systemImage: "person")
        }
    }
}
