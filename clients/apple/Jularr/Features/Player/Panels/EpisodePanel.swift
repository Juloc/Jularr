import SwiftUI

/// The season's episodes; a tap plays one in the same player.
struct EpisodePanel: View {
    let model: PlayerModel
    @State private var chosen: Int?

    private var running: Episode? {
        RunningEpisode.find(in: model.seasons, asset: model.assetID, season: model.item?.season, number: model.item?.episode)
    }

    var body: some View {
        let shown = chosen ?? running?.season ?? model.seasons.first?.number
        ScrollViewReader { list in
            List {
                if model.seasons.count > 1 {
                    Section {
                        seasonPicker(shown)
                    }
                    .listRowBackground(Color.clear)
                }
                Section {
                    ForEach(model.seasons.first { $0.number == shown }?.episodes ?? []) { episode in
                        row(episode, isRunning: episode.id == running?.id)
                            .id(episode.id)
                    }
                }
                .listRowBackground(PanelStyle.row)
            }
            // Also when the list or the file's facts arrive after the panel.
            .task(id: running?.id) {
                if let id = running?.id { list.scrollTo(id, anchor: .center) }
            }
        }
    }

    @ViewBuilder private func seasonPicker(_ shown: Int?) -> some View {
        let picker = Picker(Texts.season, selection: Binding(get: { shown ?? 0 }, set: { chosen = $0 })) {
            ForEach(model.seasons) { Text(verbatim: Texts.seasonName($0.number)).tag($0.number) }
        }
        // Many seasons do not fit side by side.
        if model.seasons.count > 4 {
            picker.pickerStyle(.menu)
        } else {
            picker.pickerStyle(.segmented)
        }
    }

    private func row(_ episode: Episode, isRunning: Bool) -> some View {
        Button {
            if let asset = episode.assetID { model.playEpisode(asset) }
        } label: {
            HStack(spacing: 12) {
                RemoteImage(url: episode.imageURL ?? model.title.backdropURL)
                    .frame(width: 112, height: 63)
                    .overlay(alignment: .bottom) {
                        if !episode.isCompleted || isRunning {
                            EpisodeProgress(model: isRunning ? model : nil, stored: episode.progress)
                        }
                    }
                    .clipShape(Theme.episodeShape)
                VStack(alignment: .leading, spacing: 4) {
                    Text(verbatim: episode.name.map { "\(episode.number). \($0)" } ?? Texts.episode("\(episode.number)"))
                        .font(.subheadline.weight(isRunning ? .semibold : .regular)).lineLimit(3)
                    if isRunning {
                        Label(Texts.playingNow, systemImage: "play.fill").font(.footnote)
                    } else if let minutes = episode.minutes {
                        Text(verbatim: Texts.minutes(minutes)).font(.footnote).foregroundStyle(.secondary)
                    }
                }
                .multilineTextAlignment(.leading)
                Spacer(minLength: 0)
                if episode.isCompleted, !isRunning {
                    Image(systemName: "checkmark.circle.fill").foregroundStyle(.secondary)
                        .accessibilityLabel(Texts.watched)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(episode.assetID == nil)
        .opacity(episode.assetID == nil ? 0.5 : 1)
        .accessibilityAddTraits(isRunning ? .isSelected : [])
        .accessibilityIdentifier("episode-\(episode.season)-\(episode.number)")
    }
}

/// How far an episode is. Its own view: the time runs on several times a second, and only this line follows it, not the whole list.
private struct EpisodeProgress: View {
    /// Only for the episode that plays.
    let model: PlayerModel?
    let stored: Double?

    private var progress: Double? {
        guard let model, model.duration > 0 else { return stored }
        return max(0, min(1, model.position / model.duration))
    }

    var body: some View {
        if let progress {
            ProgressView(value: progress).tint(.white).padding(.horizontal, 8).padding(.bottom, 6)
        }
    }
}
