import SwiftUI

struct DetailsView: View {
    let id: String
    @Environment(AppModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass
    @State private var season: Int?

    var body: some View {
        let title = model.title(id)
        content(title)
            .navigationBarTitleDisplayMode(.inline)
            .task(id: id) { await model.openDetails(id) }
    }

    @ViewBuilder private func content(_ title: Title?) -> some View {
        if let title {
            page(title, model.details[id])
        } else if model.details[id]?.failure != nil {
            ContentUnavailableView {
                Label(Texts.detailsFailed, systemImage: "wifi.exclamationmark")
            } actions: {
                retry
            }
        } else {
            ProgressView()
        }
    }

    private var retry: some View {
        Button(Texts.tryAgain) { Task { await model.openDetails(id) } }
            .buttonStyle(.glass)
            .controlSize(.large)
    }

    private func page(_ title: Title, _ data: DetailsData?) -> some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                HeroPicture(url: title.backdropURL ?? title.posterURL, height: heroHeight) {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(title.name).font(.largeTitle.bold())
                        Text(title.factsLine(seasons: data?.seasonCount, runtimeMinutes: data?.head?.runtimeMinutes,
                                             viewer: model.viewerLanguages))
                            .font(.subheadline).foregroundStyle(.primary.opacity(0.85))
                    }
                }
                VStack(alignment: .leading, spacing: 16) {
                    MainAction(title: title, requestable: data?.head?.isRequestable ?? true)
                    if let resume = title.resume {
                        HStack(spacing: 12) {
                            if let progress = resume.progress { ProgressView(value: progress) }
                            Text(Texts.resumeLine(resume))
                                .font(.footnote).foregroundStyle(.secondary)
                        }
                    }
                    if let overview = title.overview { Text(overview) }
                    if data?.failure != nil {
                        Label(Texts.detailsFailed, systemImage: "wifi.exclamationmark")
                        retry
                    }
                }
                .frame(maxWidth: wide ? 620 : .infinity, alignment: .leading)
                .padding(.horizontal, 20)
                if !title.isMovie, let data, let seasons = data.seasons, !seasons.isEmpty {
                    episodes(of: title, seasons: seasons, shown: data.shownSeason(chosen: season))
                }
                extras(data)
            }
            .padding(.bottom, 24)
        }
        .ignoresSafeArea(edges: .top)
        // Scrolled text fades out under the clock and the buttons.
        .scrollEdgeEffectStyle(.soft, for: .top)
        .background { PageBackdrop(url: title.backdropURL ?? title.posterURL) }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                let marked = model.favorite(of: title) == true
                Button(Texts.toggleFavorite(marked), systemImage: marked ? "heart.fill" : "heart") {
                    Task { await model.toggleWatchlist(title) }
                }
            }
        }
    }

    private var wide: Bool { sizeClass == .regular }

    private var heroHeight: CGFloat { wide ? 520 : 390 }

    private func episodes(of title: Title, seasons: [Season], shown: Int?) -> some View {
        let picker = Picker(Texts.season, selection: Binding(get: { shown ?? 0 }, set: { season = $0 })) {
            ForEach(seasons) { Text(verbatim: Texts.seasonName($0.number)).tag($0.number) }
        }
        return VStack(alignment: .leading, spacing: 14) {
            // Many seasons do not fit side by side.
            if seasons.count > 4 {
                picker.pickerStyle(.menu)
            } else {
                picker.pickerStyle(.segmented)
            }
            ForEach(seasons.first { $0.number == shown }?.episodes ?? []) { episode in
                Button { model.play(title, assetID: episode.assetID) } label: { row(episode, of: title) }
                    .buttonStyle(.plain)
                    .disabled(!episode.isPlayable)
            }
        }
        .frame(maxWidth: wide ? 620 : .infinity)
        .padding(.horizontal, 20)
    }

    private func row(_ episode: Episode, of title: Title) -> some View {
        HStack(spacing: 12) {
            RemoteImage(url: episode.imageURL ?? title.backdropURL)
                .frame(width: 128, height: 72)
                .overlay(alignment: .bottom) {
                    if let progress = episode.progress {
                        ProgressView(value: progress).tint(.white).padding(.horizontal, 10).padding(.bottom, 8)
                    }
                }
                .clipShape(Theme.episodeShape)
                .opacity(episode.isPlayable ? 1 : 0.5)
            VStack(alignment: .leading, spacing: 4) {
                Text(verbatim: episode.name.map { "\(episode.number). \($0)" } ?? Texts.episode("\(episode.number)"))
                    .font(.subheadline.weight(.medium)).lineLimit(2)
                if let minutes = episode.minutes {
                    Text(verbatim: Texts.minutes(minutes)).font(.footnote).foregroundStyle(.secondary)
                }
            }
            .multilineTextAlignment(.leading)
            Spacer(minLength: 0)
        }
        .contentShape(Rectangle())
    }

    /// The card as the app knows it best, with the episode numbers the relation brought.
    private func shownRelated(_ card: Title) -> Title {
        var shown = model.title(card.id) ?? card
        if shown.episodes == nil { shown.episodes = card.episodes }
        return shown
    }

    @ViewBuilder private func extras(_ data: DetailsData?) -> some View {
        if let cast = data?.cast, !cast.isEmpty {
            Shelf(heading: Texts.cast) {
                ForEach(cast) { member in
                    NavigationLink(value: Route.person(member)) {
                        VStack(spacing: 6) {
                            PersonPicture(person: member, size: 76)
                            Text(member.name).font(.caption).multilineTextAlignment(.center).lineLimit(2, reservesSpace: true)
                        }
                        .frame(width: 84)
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("person-\(member.id)")
                }
            }
        }
        if let related = data?.related, !related.isEmpty {
            Shelf(heading: Texts.related) {
                ForEach(related.map { shownRelated($0) }) {
                    TitleCard(title: $0, place: .related, width: wide ? 150 : 122)
                }
            }
            .task(id: related.map(\.id)) { model.learn(about: related) }
        }
    }
}
