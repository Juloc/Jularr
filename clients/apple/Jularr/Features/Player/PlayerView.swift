import AVKit
import SwiftUI

/// Our own controls from Apple's glass buttons, in the same places as Apple's player.
struct PlayerView: View {
    private let scrubbing: Bool
    @State private var model: PlayerModel
    @State private var pictureInPicture = PictureInPicture()
    @State private var controlsShown = true
    /// The controls just came with a tap that may become a double tap, so they take no touch yet.
    @State private var settling = false
    /// Where the slider is while it is dragged; the player seeks when it is let go.
    @State private var dragged: Double?
    @State private var dragging = false
    /// Counts the viewer's touches, so the controls stay while they are used.
    @State private var touches = 0
    @State private var settingsShown = false
    /// The app was in the background, so the small window may be open.
    @State private var wasAway = false
    @Environment(\.imageStore) private var pictures
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.verticalSizeClass) private var height

    init(title: Title, assetID: Int64? = nil, playback: any PlaybackSource, scrubbing: Bool = false,
         onClosed: @escaping @MainActor () async -> Void = {}, onUnauthorized: @escaping @MainActor () -> Void = {}) {
        self.scrubbing = scrubbing
        _model = State(initialValue: PlayerModel(title: title, assetID: assetID, source: playback,
                                                 onClosed: onClosed, onUnauthorized: onUnauthorized))
    }

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            VideoLayer(player: model.player, pictureInPicture: pictureInPicture, format: model.format)
                .ignoresSafeArea()
            TouchLayer(model: model, controls: $controlsShown, settling: $settling, close: { dismiss() })
            if shown { shade }
            let first = model.subtitles.text(atMs: model.positionMs)
            // On a phone held sideways two lines do not fit between the buttons and the slider.
            let second = height == .compact && shown ? nil : model.secondSubtitles.text(atMs: model.positionMs)
            if first != nil || second != nil {
                SubtitleOverlay(first: first, second: second, style: model.subtitleStyle)
                    .frame(maxHeight: .infinity, alignment: .bottom)
                    .padding(.bottom, !shown ? 24 : height == .compact ? 90 : 130)
            }
            status.allowsHitTesting(!settling)
            VStack(spacing: 0) {
                top.outOfSight(!shown)
                Spacer()
                bottom
            }
            .padding(.horizontal, 20)
            .padding(.vertical, 12)
            .allowsHitTesting(!settling)
        }
        .foregroundStyle(.white)
        .tint(.white)
        .environment(\.colorScheme, .dark)
        .statusBarHidden()
        .onAppear { model.start(pictures: pictures) }
        .onDisappear { model.close() }
        .onChange(of: model.isDone) { if model.isDone { dismiss() } }
        .onChange(of: scenePhase) {
            if scenePhase == .background {
                wasAway = true
                model.leave()
            } else if scenePhase == .active, wasAway {
                wasAway = false
                pictureInPicture.stop()
            }
        }
        // Hidden after three seconds of playing without a touch.
        .task(id: [controlsShown ? 1 : 0, model.state == .playing ? 1 : 0, dragging ? 1 : 0, touches]) {
            // With VoiceOver the controls stay, because a touch on the video cannot bring them back.
            guard model.source.autoHidesControls, !UIAccessibility.isVoiceOverRunning,
                  controlsShown, model.state == .playing, !dragging else { return }
            do {
                try await Task.sleep(for: .seconds(3))
                controlsShown = false
            } catch {}
        }
        .sheet(isPresented: $settingsShown) {
            PlayerSettingsView(model: model)
                .presentationDetents([.medium, .large])
                .presentationSizing(.form)
                .preferredColorScheme(.dark)
        }
    }

    private var isScrubbing: Bool { scrubbing || dragging }

    /// Without a running video the way out stays on screen.
    private var shown: Bool {
        switch model.state {
        case .playing, .paused, .buffering: controlsShown
        default: true
        }
    }

    private var isFailed: Bool {
        if case .failed = model.state { true } else { false }
    }

    @ViewBuilder private var status: some View {
        switch model.state {
        case .loading, .buffering:
            ProgressView().controlSize(.large)
        case .waiting(let attempt, let maximum):
            VStack(spacing: 12) {
                ProgressView().controlSize(.large)
                Text(Texts.waking(attempt, of: maximum))
            }
        case .failed(let text):
            PlayerFailure(text: text) { model.retry() }
        case .playing, .paused:
            if shown && !isScrubbing && !model.cardDue { center }
        }
    }

    private var top: some View {
        HStack(spacing: 12) {
            round(Texts.close, "xmark") { dismiss() }
            VStack(alignment: .leading) {
                Text(model.title.name).font(.headline)
                Text(verbatim: model.line).font(.subheadline).foregroundStyle(.secondary)
            }
            Spacer()
            RoutePicker()
                .frame(width: 44, height: 44)
                .glassEffect(.regular.interactive(), in: Circle())
            round(Texts.pip, "pip.enter") { pictureInPicture.start() }
        }
    }

    private var nextLine: String {
        guard let item = model.nextItem, let season = item.season, let episode = item.episode else { return "" }
        return Texts.episodeLine(item, season: season, episode: episode)
    }

    private var center: some View {
        GlassEffectContainer(spacing: 40) {
            HStack(spacing: 48) {
                round(Texts.back, "10.arrow.trianglehead.counterclockwise") {
                    model.seek(to: model.position - Double(TapCounter.backSeconds))
                }
                Button {
                    touches += 1
                    model.toggle()
                } label: {
                    Image(systemName: model.wantsPlay ? "pause.fill" : "play.fill")
                        .font(.largeTitle)
                        .frame(width: 56, height: 56)
                }
                .buttonStyle(.glass)
                .buttonBorderShape(.circle)
                .accessibilityLabel(model.wantsPlay ? Texts.pause : Texts.play)
                round(Texts.forward, "30.arrow.trianglehead.clockwise") {
                    model.seek(to: model.position + Double(TapCounter.forwardSeconds))
                }
            }
        }
        .controlSize(.large)
    }

    /// Dark where words lie on the video, so they are read on a bright picture too.
    private var shade: some View {
        LinearGradient(stops: [.init(color: .black.opacity(0.65), location: 0), .init(color: .black.opacity(0.2), location: 0.35),
                               .init(color: .black.opacity(0.2), location: 0.6), .init(color: .black.opacity(0.65), location: 1)],
                       startPoint: .top, endPoint: .bottom)
            .ignoresSafeArea()
            .allowsHitTesting(false)
    }

    /// On a phone held sideways the subtitles need the room above the slider, so the button joins the lowest row.
    private var skipsInRow: Bool { height == .compact && shown }

    @ViewBuilder private var skipButton: some View {
        if !model.cardDue, let marker = model.shownMarker {
            Button(Texts.skip(marker.kind)) { model.skip(marker) }
                .buttonStyle(.glass)
                .buttonBorderShape(.capsule)
                .controlSize(skipsInRow ? .regular : .large)
        }
    }

    private var bottom: some View {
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
            VStack(spacing: 8) {
                slider
                HStack(spacing: 0) {
                    Text(verbatim: "\(clock(dragged ?? model.position)) / \(clock(model.duration))")
                        .font(.subheadline.monospacedDigit())
                        // Stays one line beside the buttons in a narrow window.
                        .lineLimit(1)
                        .minimumScaleFactor(0.7)
                        .accessibilityIdentifier("player-time")
                    Spacer(minLength: 8)
                    if skipsInRow { skipButton.padding(.trailing, 10) }
                    menus
                }
            }
            .outOfSight(!shown || isFailed || model.duration <= 0)
        }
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

    /// Only what the file has.
    private var menus: some View {
        HStack(spacing: 10) {
            if !model.chapters.isEmpty { chapterMenu }
            if model.tracks.audio.count > 1 { audioMenu }
            if !model.tracks.subtitles.isEmpty { subtitleMenu }
            settingsButton
        }
        .buttonStyle(.glass)
        .buttonBorderShape(.circle)
        .simultaneousGesture(TapGesture().onEnded { touches += 1 })
    }

    private var chapterMenu: some View {
        Menu {
            ForEach(Array(model.chapters.enumerated()), id: \.offset) { index, chapter in
                Button("\(chapter.name ?? Texts.chapter(index + 1)) · \(clock(Double(chapter.startMs) / 1000))") {
                    model.seek(to: Double(chapter.startMs) / 1000)
                }
            }
        } label: { symbol(Texts.chapters, "list.bullet") }
    }

    private var audioMenu: some View {
        Menu {
            Picker(Texts.audio, selection: Binding(get: { model.audioKey ?? "" }, set: { model.chooseAudio($0) })) {
                ForEach(Array(model.tracks.audio.enumerated()), id: \.element.key) { index, track in
                    Text(verbatim: Texts.track(track, number: index + 1)).tag(track.key)
                }
            }
        } label: { symbol(Texts.audio, "waveform") }
    }

    private var subtitleMenu: some View {
        Menu {
            Picker(Texts.subtitles, selection: Binding(get: { model.subtitleKey }, set: { model.chooseSubtitle($0) })) {
                Text(Texts.off).tag(String?.none)
                ForEach(Array(model.tracks.subtitles.enumerated()), id: \.element.key) { index, track in
                    Text(verbatim: Texts.track(track, number: index + 1)).tag(String?.some(track.key))
                }
            }
        } label: { symbol(Texts.subtitles, "captions.bubble") }
    }

    private var settingsButton: some View {
        Button {
            settingsShown = true
        } label: { symbol(Texts.settings, "gearshape") }
        .accessibilityIdentifier("player-settings")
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

    private func symbol(_ label: String, _ name: String) -> some View {
        Image(systemName: name)
            .frame(width: 26, height: 26)
            .accessibilityLabel(label)
    }

    private func round(_ label: String, _ name: String, action: @escaping () -> Void) -> some View {
        Button {
            touches += 1
            action()
        } label: {
            Image(systemName: name)
                .font(.title3)
                .frame(width: 30, height: 30)
        }
        .buttonStyle(.glass)
        .buttonBorderShape(.circle)
        .accessibilityLabel(label)
    }
}

private extension View {
    /// Out of sight and out of reach, but still in its place, so an open menu stays open.
    func outOfSight(_ isOut: Bool) -> some View {
        opacity(isOut ? 0 : 1).allowsHitTesting(!isOut).accessibilityHidden(isOut)
    }
}
