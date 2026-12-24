import SwiftUI

/// The chapters as pictures over the lower edge; the running one has a ring and shows how far it is.
struct ChapterStrip: View {
    let model: PlayerModel
    let close: () -> Void
    @Environment(\.verticalSizeClass) private var height

    private var width: CGFloat { height == .compact ? 160 : 200 }

    var body: some View {
        let running = ChapterMath.running(model.chapters, atMs: model.positionMs)
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 12) {
                Text(Texts.chapters).font(.headline).accessibilityIdentifier("chapter-strip")
                Spacer()
                Button(action: close) { Image(systemName: "xmark").frame(width: 24, height: 24) }
                    .buttonStyle(.glass)
                    .buttonBorderShape(.circle)
                    .accessibilityLabel(Texts.close)
                    .accessibilityIdentifier("chapters-close")
            }
            .padding(.horizontal, 20)
            ScrollViewReader { row in
                ScrollView(.horizontal) {
                    LazyHStack(alignment: .top, spacing: 12) {
                        ForEach(Array(model.chapters.enumerated()), id: \.offset) { index, chapter in
                            card(index, chapter, isRunning: index == running).id(index)
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.vertical, 4)
                }
                .scrollIndicators(.hidden)
                .frame(height: width * 9 / 16 + 60)
                .onAppear { row.scrollTo(running, anchor: .center) }
            }
        }
        .padding(.bottom, 8)
    }

    private func card(_ index: Int, _ chapter: PlaybackChapter, isRunning: Bool) -> some View {
        let name = chapter.name ?? Texts.chapter(index + 1)
        let start = TimeText.clock(seconds: Int(chapter.startMs / 1000))
        let durationMs = model.durationMs ?? 0
        return Button {
            model.seek(to: Double(chapter.startMs) / 1000)
            close()
        } label: {
            VStack(alignment: .leading, spacing: 4) {
                ChapterPicture(model: model, position: ChapterMath.picture(of: index, in: model.chapters, durationMs: durationMs))
                    .frame(width: width, height: width * 9 / 16)
                    .overlay(alignment: .bottom) {
                        if isRunning {
                            ProgressView(value: ChapterMath.progress(of: index, in: model.chapters, atMs: model.positionMs,
                                                                     durationMs: durationMs))
                                .tint(.white)
                                .padding(8)
                        }
                    }
                    .clipShape(Theme.episodeShape)
                    .overlay { if isRunning { Theme.episodeShape.stroke(.white, lineWidth: 3) } }
                Text(verbatim: name).font(.subheadline.weight(.medium)).lineLimit(1)
                Text(verbatim: start).font(.footnote.monospacedDigit()).foregroundStyle(.secondary)
            }
            .frame(width: width, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(isRunning ? .isSelected : [])
        .accessibilityIdentifier("chapter-\(index)")
    }
}

/// A chapter's picture from the preview sheets; it keeps its cut, so the sheet may leave the memory again.
private struct ChapterPicture: View {
    let model: PlayerModel
    let position: Int64
    @State private var picture: UIImage?

    var body: some View {
        switch model.preview {
        case .sheets(let info):
            ZStack {
                Color.white.opacity(0.1)
                if let picture { Image(uiImage: picture).resizable().scaledToFill() }
            }
            .task(id: position) {
                guard let tile = info.tile(atMs: position), let asset = model.assetID else { return }
                await model.sheets.load(tile.sheet, of: asset, from: model.source)
                picture = model.sheets.picture(info, atMs: position)
            }
        case .titlePicture:
            RemoteImage(url: model.title.backdropURL)
        case .none:
            Color.white.opacity(0.1)
        }
    }
}
