import SwiftUI

/// A cover and the text under it are two controls: the cover plays, the text opens the page.
struct TitleCard: View {
    enum Format { case poster, wide }

    let title: Title
    let place: CoverPlace
    var format = Format.poster
    /// Nil fills the column of a grid.
    var width: CGFloat? = 122
    var inContinueWatching = false
    @Environment(AppModel.self) private var model

    var body: some View {
        let marks = CoverMarks.marks(for: model.counted(title), at: place)
        VStack(alignment: .leading, spacing: 6) {
            Button { model.tap(.cover, on: title) } label: { cover(marks) }
                .buttonStyle(.plain)
                .accessibilityLabel(coverLabel(marks.tag))
                .accessibilityIdentifier("cover-\(title.id)")
                .contextMenu { TitleMenu(title: title, inContinueWatching: inContinueWatching) }
                // Beside the cover's button and not inside it, so a tap never does both.
                .overlay(alignment: .topTrailing) {
                    if marks.heart { CoverHeart(title: title) }
                }
            Button { model.tap(.text, on: title) } label: { caption }
                .buttonStyle(.plain)
                .accessibilityLabel("\(title.name), \(Texts.details)")
                .accessibilityIdentifier("title-\(title.id)")
                .contextMenu { TitleMenu(title: title, inContinueWatching: inContinueWatching) }
        }
        .frame(width: width)
    }

    private func coverLabel(_ tag: CoverTag?) -> String {
        let action = title.state == .available ? Texts.play : Texts.details
        let parts: [String?] = [title.name, action, tag.map(Texts.spokenTag)]
        return parts.compactMap { $0 }.joined(separator: ", ")
    }

    private func cover(_ marks: CoverMarks) -> some View {
        RemoteImage(url: format == .wide ? title.backdropURL ?? title.guessedBackdropURL ?? title.posterURL : title.posterURL,
                    fallback: format == .wide ? title.posterURL : nil)
            .aspectRatio(format == .wide ? 16 / 9 : 2 / 3, contentMode: .fit)
            .overlay(alignment: .bottom) {
                if inContinueWatching, let progress = title.resume?.progress {
                    ProgressView(value: progress)
                        .tint(.white)
                        .padding(.horizontal, 12)
                        .padding(.bottom, 10)
                        .background(alignment: .bottom) {
                            LinearGradient(colors: [.clear, .black.opacity(0.6)], startPoint: .top, endPoint: .bottom)
                                .frame(height: 34)
                        }
                }
            }
            .overlay { CardStateBadge(state: title.state) }
            .overlay {
                if let tag = marks.tag { CoverTagLabel(tag: tag, besideHeart: marks.heart) }
            }
            .clipShape(Theme.cardShape)
            .contentShape(.contextMenuPreview, Theme.cardShape)
    }

    private var caption: some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(title.name).font(.subheadline.weight(.medium)).lineLimit(1)
            Text(subtitle).font(.caption).foregroundStyle(.secondary).lineLimit(1)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .contentShape(Rectangle())
    }

    private var subtitle: String {
        if inContinueWatching, let resume = title.resume {
            let line = Texts.resumeLine(resume)
            if !line.isEmpty { return line }
        }
        // A space keeps the caption two lines high.
        return title.shortStateText ?? title.year.map(String.init) ?? " "
    }
}

struct TitleMenu: View {
    let title: Title
    let inContinueWatching: Bool
    @Environment(AppModel.self) private var model

    var body: some View {
        ForEach(TapRules.menu(state: title.state, inContinueWatching: inContinueWatching), id: \.self) { item in
            Button(role: item == .removeFromContinue ? .destructive : nil) {
                model.perform(item, on: title)
            } label: {
                switch item {
                case .resume: Label(Texts.resume, systemImage: "play")
                case .play: Label(Texts.play, systemImage: "play")
                case .load: Label(Texts.load, systemImage: "icloud.and.arrow.down")
                case .cancelLoad: Label(Texts.cancel, systemImage: "xmark")
                case .details: Label(Texts.details, systemImage: "info.circle")
                case .watchlist:
                    let marked = model.favorite(of: title) == true
                    Label(Texts.toggleFavorite(marked), systemImage: marked ? "heart.fill" : "heart")
                case .removeFromContinue: Label(Texts.removeFromContinue, systemImage: "minus.circle")
                }
            }
        }
    }
}

/// A row of the start page with its heading.
struct Shelf<Content: View>: View {
    let heading: String
    var more: Route?
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Group {
                if let more {
                    NavigationLink(value: more) {
                        HStack(spacing: 4) {
                            Text(heading)
                            Image(systemName: "chevron.right").font(.footnote.weight(.bold)).foregroundStyle(.secondary)
                        }
                    }
                    .buttonStyle(.plain)
                } else {
                    Text(heading)
                }
            }
            .font(.title3.bold())
            .padding(.horizontal, 20)
            .accessibilityAddTraits(.isHeader)
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 12) { content }
                    .padding(.horizontal, 20)
            }
            .scrollIndicators(.hidden)
        }
    }
}

/// The title picture: under the status bar and, on iPad, under the sidebar. A mask lets it fade into whatever
/// lies behind the page, so no edge shows. A shade in the page colour at the top keeps the status bar, which
/// follows the system, readable.
struct HeroPicture<Content: View>: View {
    let url: URL?
    let height: CGFloat
    @ViewBuilder var content: Content

    var body: some View {
        RemoteImage(url: url)
            .frame(height: height)
            .overlay {
                LinearGradient(stops: [.init(color: Color(.systemBackground).opacity(0.55), location: 0),
                                       .init(color: Color(.systemBackground).opacity(0), location: 0.22)],
                               startPoint: .top, endPoint: .bottom)
                    .allowsHitTesting(false)
            }
            .mask {
                LinearGradient(stops: [.init(color: .black, location: 0.3), .init(color: .black.opacity(0.3), location: 0.62),
                                       .init(color: .black.opacity(0.1), location: 0.78), .init(color: .clear, location: 0.98)],
                               startPoint: .top, endPoint: .bottom)
            }
            .backgroundExtensionEffect()
            .overlay(alignment: .bottomLeading) {
                content.padding(20)
            }
    }
}
