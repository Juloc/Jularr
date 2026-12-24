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
    /// The row's width, which a side panel makes smaller.
    @State private var rowWidth: CGFloat = 0

    /// What the row has to bring into sight again when it changes.
    private struct Reveal: Hashable {
        let open: PlayerPanel?
        let width: CGFloat
    }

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
            Button(Texts.skip(marker.kind)) { model.skip(marker) }
                .buttonStyle(.glass)
                .buttonBorderShape(.capsule)
                .controlSize(skipsInRow ? .regular : .large)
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
    /// end, and the button of an open panel is moved into sight.
    private var row: some View {
        let buttons = PlayerButton.shown(
            episodes: !model.seasons.isEmpty, chapters: !model.chapters.isEmpty, audio: !model.tracks.audio.isEmpty,
            subtitles: !model.tracks.subtitles.isEmpty, next: model.item?.next != nil)
        return ScrollViewReader { scroller in
            ScrollView(.horizontal) {
                GlassEffectContainer(spacing: 4) {
                    HStack(spacing: 8) {
                        ForEach(buttons, id: \.self) { button in
                            capsule(button)
                                .id(button)
                                // The next episode stands apart from the choices.
                                .padding(.leading, button == .next ? 14 : 0)
                        }
                    }
                }
                .padding(.vertical, 4)
            }
            .defaultScrollAnchor(.leading, for: .initialOffset)
            .defaultScrollAnchor(.trailing, for: .alignment)
            .scrollIndicators(.hidden)
            .scrollBounceBehavior(.basedOnSize, axes: .horizontal)
            // The buttons arrive as the file's facts load: a new row starts at its left end again.
            .id(buttons)
            .simultaneousGesture(TapGesture().onEnded { touched() })
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { rowWidth = $0 }
            .task(id: Reveal(open: open, width: rowWidth)) {
                guard let button = buttons.first(where: { isOpen($0) }) else { return }
                // After the panel has slid in, the row has its final room.
                do { try await Task.sleep(for: .milliseconds(400)) } catch { return }
                withAnimation(.snappy) { scroller.scrollTo(button, anchor: .center) }
            }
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
