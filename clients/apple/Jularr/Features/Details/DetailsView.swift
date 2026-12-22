import SwiftUI

struct DetailsView: View {
    let id: String
    @Environment(AppModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass
    @State private var season: Int?

    var body: some View {
        let title = model.title(id)
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                HeroPicture(url: title.backdropURL, height: heroHeight) {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(title.name).font(.largeTitle.bold())
                        Text(title.factsLine).font(.subheadline).foregroundStyle(.primary.opacity(0.85))
                    }
                }
                VStack(alignment: .leading, spacing: 16) {
                    MainAction(title: title)
                    if let resume = title.resume {
                        HStack(spacing: 12) {
                            ProgressView(value: resume.progress)
                            Text(TimeText.resumeLine(label: resume.label, seconds: resume.secondsLeft))
                                .font(.footnote).foregroundStyle(.secondary)
                        }
                    }
                    Text(title.overview)
                }
                .frame(maxWidth: wide ? 620 : .infinity, alignment: .leading)
                .padding(.horizontal, 20)
                if title.kind != .movie, !title.episodes.isEmpty {
                    episodes(of: title)
                } else {
                    extras(of: title)
                }
            }
            .padding(.bottom, 24)
        }
        .ignoresSafeArea(edges: .top)
        // Scrolled text fades out under the clock and the buttons.
        .scrollEdgeEffectStyle(.soft, for: .top)
        .background { PageBackdrop(url: title.backdropURL) }
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button(Texts.remember, systemImage: model.watchlist.contains(id) ? "bookmark.fill" : "bookmark") {
                    model.toggleWatchlist(title)
                }
            }
        }
    }

    private var wide: Bool { sizeClass == .regular }

    private var heroHeight: CGFloat { wide ? 520 : 390 }

    private func episodes(of title: Title) -> some View {
        let seasons = Set(title.episodes.map(\.season)).sorted()
        let current = season ?? title.episodes.first { $0.progress < 1 }?.season ?? seasons.first ?? 1
        return VStack(alignment: .leading, spacing: 14) {
            Picker(Texts.season, selection: Binding(get: { current }, set: { season = $0 })) {
                ForEach(seasons, id: \.self) { Text(verbatim: "\(Texts.season) \($0)").tag($0) }
            }
            .pickerStyle(.segmented)
            ForEach(title.episodes.filter { $0.season == current }) { episode in
                Button { model.playing = title } label: {
                    HStack(spacing: 12) {
                        RemoteImage(url: title.backdropURL)
                            .frame(width: 128, height: 72)
                            .overlay(alignment: .bottom) {
                                if episode.progress > 0 {
                                    ProgressView(value: episode.progress).tint(.white).padding(.horizontal, 10).padding(.bottom, 8)
                                }
                            }
                            .clipShape(Theme.episodeShape)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(verbatim: "\(episode.number). \(episode.name)").font(.subheadline.weight(.medium)).lineLimit(2)
                            Text(verbatim: "\(episode.minutes) \(Texts.minutes)").font(.footnote).foregroundStyle(.secondary)
                        }
                        .multilineTextAlignment(.leading)
                        Spacer(minLength: 0)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
        }
        .frame(maxWidth: wide ? 620 : .infinity)
        .padding(.horizontal, 20)
    }

    @ViewBuilder private func extras(of title: Title) -> some View {
        if !title.cast.isEmpty {
            Shelf(heading: Texts.cast) {
                ForEach(title.cast, id: \.self) { name in
                    VStack(spacing: 6) {
                        Text(verbatim: name.split(separator: " ").compactMap(\.first).map(String.init).joined())
                            .font(.title2)
                            .foregroundStyle(.secondary)
                            .frame(width: 76, height: 76)
                            .background(Color(.tertiarySystemFill), in: Circle())
                            .accessibilityHidden(true)
                        Text(name).font(.caption).multilineTextAlignment(.center).lineLimit(2, reservesSpace: true)
                    }
                    .frame(width: 84)
                }
            }
        }
        Shelf(heading: Texts.related) {
            ForEach(model.titles(model.catalog.related.filter { $0 != title.id })) {
                TitleCard(title: $0, width: wide ? 150 : 122)
            }
        }
    }
}
