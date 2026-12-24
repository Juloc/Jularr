import SwiftUI

/// The lower edge: skip or the next episode, the time, the slider and the row of choices.
struct PlayerBottomBar: View {
    let model: PlayerModel
    let open: PlayerPanel?
    let shown: Bool
    let scrubbing: Bool
    @Binding var dragged: Double?
    @Binding var dragging: Bool
    let touched: () -> Void
    let choose: (PlayerButton) -> Void
    @Environment(\.verticalSizeClass) private var height
    @State private var position = ScrollPosition()
    /// What of the row is seen.
    @State private var span = Span()
    /// Where each button lies in the row.
    @State private var places: [PlayerButton: ClosedRange<Double>] = [:]

    private struct Span: Equatable, Sendable {
        var offset: Double = 0
        var viewport: Double = 0
        var content: Double = 0
    }

    /// What the row has to bring into sight again when it changes.
    private struct Reveal: Hashable {
        let button: PlayerButton?
        let place: ClosedRange<Double>?
        let viewport: Double
        let content: Double
    }

    nonisolated private static let rowSpace = "player-row-content"
    private static let fade: CGFloat = 24

    private var isScrubbing: Bool { scrubbing || dragging }

    /// On a phone held sideways the button joins the time's row, so the subtitles keep their room.
    private var skipsInRow: Bool { height == .compact && shown }

    private var isFailed: Bool {
        if case .failed = model.state { true } else { false }
    }

    var body: some View {
        VStack(spacing: 8) {
            // The skip button and the card stay when the controls are hidden.
            HStack(spacing: 0) {
                Spacer(minLength: 0)
                if model.cardDue {
                    NextEpisodeCard(line: nextLine, secondsLeft: model.countdown,
                                    cancel: { model.cancelNext() }, play: { model.playNext() })
                } else if !skipsInRow {
                    skipButton
                }
            }
            .opacity(isScrubbing ? 0 : 1)
            VStack(spacing: 6) {
                HStack(spacing: 0) {
                    Text(verbatim: "\(clock(dragged ?? model.position)) / \(clock(model.duration))")
                        .font(.subheadline.monospacedDigit())
                        .lineLimit(1)
                        .accessibilityIdentifier("player-time")
                    Spacer(minLength: 8)
                    if skipsInRow { skipButton }
                }
                slider
                row
            }
            .outOfSight(!shown || isFailed || model.duration <= 0)
        }
    }

    @ViewBuilder private var skipButton: some View {
        if !model.cardDue, let marker = model.shownMarker {
            Button { model.skip(marker) } label: {
                Text(Texts.skip(marker.kind))
                    .lineLimit(1)
                    .padding(.horizontal, skipsInRow ? 12 : 20)
                    .frame(height: skipsInRow ? 34 : 50)
                    .contentShape(.capsule)
            }
            .buttonStyle(.plain)
            .glassOverVideo(in: Capsule(), interactive: true)
        }
    }

    private var nextLine: String {
        guard let item = model.nextItem, let season = item.season, let episode = item.episode else { return "" }
        return Texts.episodeLine(item, season: season, episode: episode)
    }

    private var slider: some View {
        let length = max(model.duration, model.position, 1)
        let marks = model.chapters.map { Double($0.startMs) / 1000 / length }.filter { $0 > 0 && $0 < 1 }
        let value = Binding<Double>(get: { dragged ?? model.position }, set: { newValue in
            if dragging { dragged = newValue } else { model.seek(to: newValue) }
        })
        // Apple's own ticks hold the slider to the chapters, so the marks are drawn.
        return Slider(value: value, in: 0...length) { editing in
            dragging = editing
            if !editing, let target = dragged {
                model.seek(to: target)
                dragged = nil
            }
        }
        .accessibilityLabel(Texts.position)
        .overlay { ChapterMarks(marks: marks) }
        .overlay(alignment: .top) {
            if isScrubbing { preview(at: dragged ?? model.position).offset(y: -124) }
        }
    }

    /// Only what the title has. The row stands at the right; where it does not fit it scrolls, starting at its left
    /// end, fading out where more follows, and the button of an open panel is moved into sight.
    private var row: some View {
        let buttons = PlayerButton.shown(
            episodes: !model.seasons.isEmpty, chapters: !model.chapters.isEmpty, audio: !model.tracks.audio.isEmpty,
            subtitles: !model.tracks.subtitles.isEmpty, next: model.item?.next != nil)
        let pressed = buttons.first { isOpen($0) }
        let reveal = Reveal(button: pressed, place: pressed.flatMap { places[$0] }, viewport: span.viewport,
                            content: span.content)
        return ScrollView(.horizontal) {
            GlassEffectContainer(spacing: 4) {
                HStack(spacing: 8) {
                    ForEach(buttons, id: \.self) { button in
                        capsule(button)
                            .onGeometryChange(for: ClosedRange<Double>.self) { space in
                                let frame = space.frame(in: .named(Self.rowSpace))
                                return Double(frame.minX)...Double(max(frame.minX, frame.maxX))
                            } action: { places[button] = $0 }
                            // The next episode stands apart from the choices.
                            .padding(.leading, button == .next ? 14 : 0)
                    }
                }
                .coordinateSpace(.named(Self.rowSpace))
            }
            .padding(.vertical, 4)
        }
        .scrollPosition($position)
        .defaultScrollAnchor(.leading, for: .initialOffset)
        .defaultScrollAnchor(.trailing, for: .alignment)
        .scrollIndicators(.hidden)
        .scrollBounceBehavior(.basedOnSize, axes: .horizontal)
        .onScrollGeometryChange(for: Span.self) { seen in
            Span(offset: seen.contentOffset.x + seen.contentInsets.leading, viewport: seen.containerSize.width,
                 content: seen.contentSize.width)
        } action: { _, new in span = new }
        // The buttons arrive as the file's facts load: a new row starts at its left end again.
        .id(buttons)
        .mask { edges }
        .simultaneousGesture(TapGesture().onEnded { touched() })
        .task(id: reveal) {
            guard reveal.viewport > 0 else { return }
            guard let place = reveal.place else {
                // With no panel open a row that got less room, as after turning the device, starts at its left end.
                if reveal.content > reveal.viewport { position.scrollTo(edge: .leading) }
                return
            }
            let target = RowMath.offset(centring: place, viewport: reveal.viewport, content: reveal.content)
            withAnimation(.snappy) { position.scrollTo(x: target) }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("player-row")
    }

    /// Lets the row fade out at an edge behind which buttons wait; where all fits it changes nothing.
    private var edges: some View {
        let hidden = RowMath.hidden(offset: span.offset, viewport: span.viewport, content: span.content)
        return HStack(spacing: 0) {
            LinearGradient(colors: [.black.opacity(hidden.before ? 0 : 1), .black], startPoint: .leading, endPoint: .trailing)
                .frame(width: Self.fade)
            Rectangle()
            LinearGradient(colors: [.black, .black.opacity(hidden.after ? 0 : 1)], startPoint: .leading, endPoint: .trailing)
                .frame(width: Self.fade)
        }
    }

    @ViewBuilder private func capsule(_ button: PlayerButton) -> some View {
        let face = parts(of: button)
        let pressed = isOpen(button)
        let plain = Button {
            choose(button)
        } label: {
            HStack(spacing: 6) {
                Image(systemName: face.symbol)
                Text(verbatim: face.text).lineLimit(1)
            }
            .font(.subheadline.weight(.medium))
            .frame(minHeight: 28)
            .foregroundStyle(pressed ? Color.black : Color.white)
        }
        .accessibilityLabel(face.label)
        .accessibilityValue(face.text == face.label ? "" : face.text)
        .accessibilityIdentifier(face.identifier)
        Group {
            if pressed {
                plain.buttonStyle(.glassProminent).tint(.white)
            } else {
                plain.buttonStyle(.glass)
            }
        }
        .buttonBorderShape(.capsule)
        .controlSize(.large)
    }

    private func isOpen(_ button: PlayerButton) -> Bool {
        switch button {
        case .episodes: open == .episodes
        case .audio: open == .audio
        case .subtitles: open == .subtitles
        case .speed: open == .speed
        case .quality: open == .quality
        case .chapters, .next: false
        }
    }

    private struct Parts {
        let symbol: String
        /// The word on the button.
        let text: String
        /// What it chooses, as VoiceOver names it.
        let label: String
        let identifier: String
    }

    private func parts(of button: PlayerButton) -> Parts {
        switch button {
        case .episodes:
            Parts(symbol: "rectangle.stack", text: Texts.episodes, label: Texts.episodes, identifier: "player-episodes")
        case .chapters:
            Parts(symbol: "list.bullet", text: Texts.chapters, label: Texts.chapters, identifier: "player-chapters")
        case .audio: Parts(symbol: "waveform", text: Texts.audio, label: Texts.audio, identifier: "player-audio")
        case .subtitles:
            Parts(symbol: "captions.bubble", text: Texts.subtitles, label: Texts.subtitles, identifier: "player-subtitles")
        case .speed:
            Parts(symbol: "gauge.with.dots.needle.67percent", text: "\(model.speed.formatted())×", label: Texts.speed,
                  identifier: "player-speed")
        case .quality:
            Parts(symbol: "sparkles.tv", text: Texts.qualityName(model.quality), label: Texts.pictureQuality,
                  identifier: "player-quality")
        case .next:
            Parts(symbol: "forward.end.fill", text: Texts.nextEpisode, label: Texts.nextEpisode, identifier: "player-next")
        }
    }

    /// The server's preview picture while scrubbing; without one only the time.
    private func preview(at seconds: Double) -> some View {
        VStack(spacing: 4) {
            previewPicture(atMs: Int64(seconds * 1000))
            Text(verbatim: clock(seconds)).font(.caption.monospacedDigit())
        }
    }

    @ViewBuilder private func previewPicture(atMs position: Int64) -> some View {
        switch model.preview {
        case .titlePicture:
            RemoteImage(url: model.title.backdropURL)
                .frame(width: 160, height: 90)
                .clipShape(Theme.episodeShape)
        case .sheets(let info):
            let sheet = info.tile(atMs: position)?.sheet
            ZStack {
                if let picture = model.sheets.picture(info, atMs: position) {
                    Image(uiImage: picture).resizable().scaledToFit().clipShape(Theme.episodeShape)
                }
            }
            .frame(width: 160, height: 90)
            .task(id: sheet) {
                if let sheet, let asset = model.assetID { await model.sheets.load(sheet, of: asset, from: model.source) }
            }
        case .none:
            Color.clear.frame(width: 160, height: 90)
        }
    }

    private func clock(_ seconds: Double) -> String { TimeText.clock(seconds: Int(seconds)) }
}
