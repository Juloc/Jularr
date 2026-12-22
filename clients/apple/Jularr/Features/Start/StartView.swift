import SwiftUI

struct StartView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass
    @State private var kind: TitleKind?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                hero
                shelf(Texts.continueWatching, ids: model.continueIDs) { title in
                    TitleCard(title: title, format: .wide, width: wide ? 280 : 236, inContinueWatching: true)
                }
                shelf(Texts.requested, ids: model.requestedIDs, more: .requested) { title in
                    TitleCard(title: title, width: wide ? 150 : 122)
                }
                topTen
                shelf(Texts.recent, ids: model.catalog.recentlyAdded) { title in
                    TitleCard(title: title, width: wide ? 150 : 122)
                }
            }
            .padding(.bottom, 24)
        }
        .ignoresSafeArea(edges: .top)
        // Scrolled text fades out under the clock and the buttons.
        .scrollEdgeEffectStyle(.soft, for: .top)
        .background { PageBackdrop(url: model.title(model.catalog.hero).backdropURL, runsOut: true) }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Menu {
                    Picker(Texts.filter, selection: $kind) {
                        Text(Texts.all).tag(TitleKind?.none)
                        Text(Texts.movies).tag(TitleKind?.some(.movie))
                        Text(Texts.series).tag(TitleKind?.some(.series))
                        Text(Texts.anime).tag(TitleKind?.some(.anime))
                    }
                } label: {
                    Label(Texts.filter, systemImage: "line.3.horizontal.decrease")
                }
            }
        }
    }

    private var wide: Bool { sizeClass == .regular }

    private var heroHeight: CGFloat { wide ? 540 : 500 }

    private func filtered(_ ids: [String]) -> [Title] {
        model.titles(ids).filter { kind == nil || $0.kind == kind }
    }

    private var hero: some View {
        let title = model.title(model.catalog.hero)
        return HeroPicture(url: title.backdropURL, height: heroHeight) {
            VStack(alignment: .leading, spacing: 10) {
                Button { model.tap(.text, on: title) } label: {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(title.name).font(.largeTitle.bold())
                        Text(title.factsLine).font(.subheadline).foregroundStyle(.primary.opacity(0.85))
                        if wide {
                            Text(title.overview).lineLimit(3).frame(maxWidth: 520, alignment: .leading)
                        }
                    }
                    .multilineTextAlignment(.leading)
                }
                .buttonStyle(.plain)
                HStack(spacing: 10) {
                    Button { model.playing = title } label: {
                        Label(Texts.play, systemImage: "play.fill")
                            .foregroundStyle(Theme.onAccent)
                            .frame(maxWidth: wide ? nil : .infinity)
                    }
                    .buttonStyle(.glassProminent)
                    Button { model.toggleWatchlist(title) } label: {
                        Label(Texts.remember, systemImage: model.watchlist.contains(title.id) ? "bookmark.fill" : "bookmark")
                            .frame(maxWidth: wide ? nil : .infinity)
                    }
                    .buttonStyle(.glass)
                }
                .controlSize(.large)
            }
        }
    }

    @ViewBuilder
    private func shelf(_ heading: String, ids: [String], more: Route? = nil,
                       card: @escaping (Title) -> TitleCard) -> some View {
        let titles = filtered(ids)
        if !titles.isEmpty {
            Shelf(heading: heading, more: more) {
                ForEach(titles) { card($0) }
            }
        }
    }

    @ViewBuilder private var topTen: some View {
        let titles = filtered(model.catalog.topTen)
        if !titles.isEmpty {
            Shelf(heading: Texts.topTen) {
                ForEach(Array(titles.enumerated()), id: \.element.id) { index, title in
                    HStack(alignment: .top, spacing: 0) {
                        Text(verbatim: "\(index + 1)")
                            .font(.system(size: 110, weight: .heavy, design: .rounded))
                            .foregroundStyle(.tertiary)
                            .frame(height: wide ? 225 : 183, alignment: .bottom)
                            .accessibilityHidden(true)
                        TitleCard(title: title, width: wide ? 150 : 122)
                    }
                }
            }
        }
    }
}
