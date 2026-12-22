import SwiftUI

/// A cover and the text under it are two controls: the cover plays, the text opens the page.
struct TitleCard: View {
    enum Format { case poster, wide }

    let title: Title
    var format = Format.poster
    var width: CGFloat = 122
    var inContinueWatching = false
    @Environment(AppModel.self) private var model

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Button { model.tap(.cover, on: title) } label: { cover }
                .buttonStyle(.plain)
                .accessibilityLabel("\(title.name), \(title.state == .available ? Texts.play : Texts.details)")
                .accessibilityIdentifier("cover-\(title.id)")
                .contextMenu { TitleMenu(title: title, inContinueWatching: inContinueWatching) }
            Button { model.tap(.text, on: title) } label: { caption }
                .buttonStyle(.plain)
                .accessibilityLabel("\(title.name), \(Texts.details)")
                .contextMenu { TitleMenu(title: title, inContinueWatching: inContinueWatching) }
        }
        .frame(width: width)
    }

    private var cover: some View {
        RemoteImage(url: format == .wide ? title.backdropURL : title.posterURL)
            .aspectRatio(format == .wide ? 16 / 9 : 2 / 3, contentMode: .fit)
            .overlay(alignment: .bottom) {
                if inContinueWatching, let resume = title.resume {
                    ProgressView(value: resume.progress)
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
            return TimeText.resumeLine(label: resume.label, seconds: resume.secondsLeft)
        }
        return title.stateText ?? String(title.year)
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
                case .watchlist: Label(Texts.remember, systemImage: "bookmark")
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

/// The title picture: under the status bar and, on iPad, under the sidebar. It fades into the page, so the
/// text on its lower part has the page's own colors; a light shade at the top keeps the status bar readable.
struct HeroPicture<Content: View>: View {
    let url: URL?
    let height: CGFloat
    @ViewBuilder var content: Content

    var body: some View {
        RemoteImage(url: url)
            .frame(height: height)
            .overlay { fade.allowsHitTesting(false) }
            .backgroundExtensionEffect()
            .overlay(alignment: .bottomLeading) {
                content.padding(20)
            }
    }

    private var fade: some View {
        let page = Color(.systemBackground)
        return ZStack {
            LinearGradient(stops: [.init(color: .black.opacity(0.45), location: 0), .init(color: .clear, location: 0.22)],
                           startPoint: .top, endPoint: .bottom)
            LinearGradient(stops: [.init(color: page.opacity(0), location: 0.32), .init(color: page.opacity(0.72), location: 0.62),
                                   .init(color: page.opacity(0.92), location: 0.78), .init(color: page, location: 0.98)],
                           startPoint: .top, endPoint: .bottom)
        }
    }
}

/// While the title picture is under the navigation bar, the status bar and the bar's symbols are light; once
/// the page has scrolled past it they follow the system again.
private struct OverHeroBar: ViewModifier {
    let heroHeight: CGFloat
    @State private var past = false

    func body(content: Content) -> some View {
        content
            .onScrollGeometryChange(for: Bool.self) { geometry in
                geometry.contentOffset.y + geometry.contentInsets.top > heroHeight - 110
            } action: { _, isPast in
                past = isPast
            }
            // A color scheme for the bar only counts while it has a background, so it gets a clear one.
            .toolbarBackground(.clear, for: .navigationBar)
            .toolbarBackgroundVisibility(past ? .automatic : .visible, for: .navigationBar)
            .toolbarColorScheme(past ? nil : .dark, for: .navigationBar)
    }
}

extension View {
    func overHeroBar(heroHeight: CGFloat) -> some View { modifier(OverHeroBar(heroHeight: heroHeight)) }
}
