import SwiftUI

/// Our own controls from Apple's glass, in the same places as in the Android phone player.
struct PlayerView: View {
    /// The side panel's width, about that of the system's sidebar, and its margin.
    private static let panelWidth: CGFloat = 380
    private static let panelMargin: CGFloat = 10

    private let scrubbing: Bool
    /// The demo's picture of a video that loads in the middle.
    private let rebuffering: Bool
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
    @State private var panel: PlayerPanel?
    @State private var chaptersShown = false
    /// It has been loading for a while, so a sentence says what happens.
    @State private var slow = false
    @State private var screen = Screen()
    /// The height of what stands at the lower edge; the subtitles lie above it.
    @State private var lowerHeight: CGFloat = 130
    /// The top bar's height; a phone held sideways shows the subtitles under it.
    @State private var upperHeight: CGFloat = 50
    /// The app was in the background, so the small window may be open.
    @State private var wasAway = false
    @Environment(\.imageStore) private var pictures
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.horizontalSizeClass) private var width
    @Environment(\.verticalSizeClass) private var height

    init(title: Title, assetID: Int64? = nil, playback: any PlaybackSource, scrubbing: Bool = false, rebuffering: Bool = false,
         onClosed: @escaping @MainActor () async -> Void = {}, onUnauthorized: @escaping @MainActor () -> Void = {}) {
        self.scrubbing = scrubbing
        self.rebuffering = rebuffering
        _model = State(initialValue: PlayerModel(title: title, assetID: assetID, source: playback,
                                                 onClosed: onClosed, onUnauthorized: onUnauthorized))
    }

    /// The whole screen's height and what of it lies under the home indicator.
    private struct Screen: Equatable, Sendable {
        var height: CGFloat = 0
        var bottom: CGFloat = 0
    }

    /// The video and everything that lies over it.
    private var stage: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            // Above a sheet the whole picture stays in sight.
            VideoLayer(player: model.player, pictureInPicture: pictureInPicture, format: model.format)
                .padding(.bottom, sheetHeight)
                .ignoresSafeArea()
            Color.clear
                .onGeometryChange(for: Screen.self) { space in
                    Screen(height: space.size.height + space.safeAreaInsets.top + space.safeAreaInsets.bottom,
                           bottom: space.safeAreaInsets.bottom)
                } action: { screen = $0 }
            TouchLayer(model: model, controls: $controlsShown, settling: $settling, interrupt: { closeOpened() },
                       swipe: { swiped(startY: $0, height: $1, moveX: $2, moveY: $3) })
            if (shown && !sheetUp) || chaptersShown { shade }
            subtitles
            if !chaptersShown {
                status
                    .padding(.bottom, raised)
                    .padding(.trailing, covered)
                    .allowsHitTesting(!settling)
                controls
            } else {
                ChapterStrip(model: model) { chaptersShown = false }
                    .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { lowerHeight = $0 }
                    // Swiping down over the pictures closes them too.
                    .simultaneousGesture(DragGesture(minimumDistance: 30).onEnded { drag in
                        if drag.translation.height > 60, drag.translation.height > 2 * abs(drag.translation.width) {
                            chaptersShown = false
                        }
                    })
                    .frame(maxHeight: .infinity, alignment: .bottom)
            }
            if let panel, place == .side { sidePanel(panel) }
        }
    }

    var body: some View {
        stage
        .animation(.snappy, value: panel)
        .animation(.snappy, value: chaptersShown)
        .foregroundStyle(.white)
        .tint(.white)
        .environment(\.colorScheme, .dark)
        .statusBarHidden()
        // A swipe up from the lower edge opens the chapters and does not go home at once.
        .defersSystemGestures(on: .bottom)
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
        .task(id: [controlsShown ? 1 : 0, model.state == .playing ? 1 : 0, dragging ? 1 : 0,
                   panel == nil && !chaptersShown ? 1 : 0, touches]) {
            // With VoiceOver the controls stay, because a touch on the video cannot bring them back.
            guard model.source.autoHidesControls, !UIAccessibility.isVoiceOverRunning,
                  controlsShown, model.state == .playing, !dragging, panel == nil, !chaptersShown else { return }
            do {
                try await Task.sleep(for: .seconds(3))
                controlsShown = false
            } catch {}
        }
        .task(id: isLoading) {
            slow = false
            guard isLoading else { return }
            do {
                try await Task.sleep(for: .seconds(3))
                slow = true
            } catch {}
        }
        .sheet(isPresented: Binding(get: { panel != nil && place == .bottom },
                                    set: { shows in if !shows, place == .bottom { panel = nil } })) {
            if let panel {
                PlayerPanelView(panel: panel, model: model) { self.panel = nil }
                    .presentationDetents([.medium, .large])
                    .presentationBackgroundInteraction(.enabled(upThrough: .medium))
                    .preferredColorScheme(.dark)
                    .tint(.white)
            }
        }
    }

    private var place: PanelPlace { PanelPlace.of(compactWidth: width == .compact, compactHeight: height == .compact) }

    /// What the side panel takes from the controls' room.
    private var covered: CGFloat { panel != nil && place == .side ? Self.panelWidth + Self.panelMargin : 0 }

    /// The sheet's height at half size.
    private var sheetHeight: CGFloat { panel != nil && place == .bottom ? screen.height / 2 : 0 }

    private var raised: CGFloat { max(0, sheetHeight - screen.bottom) }

    /// Above a sheet there is only room for the picture and its subtitles, so the controls make way.
    private var sheetUp: Bool { panel != nil && place == .bottom }

    private var isScrubbing: Bool { scrubbing || dragging }

    /// Without a running video or beside an open panel the controls stay on screen.
    private var shown: Bool {
        guard panel == nil else { return true }
        return switch model.state {
        case .playing, .paused, .buffering: controlsShown
        default: true
        }
    }

    /// The state the middle of the screen shows.
    private var seen: PlayerModel.State {
        rebuffering && model.state == .playing ? .buffering : model.state
    }

    private var isLoading: Bool { seen == .loading || seen == .buffering }

    private var subtitles: some View {
        let first = model.subtitles.text(atMs: model.positionMs)
        // On a phone held sideways two lines do not fit between the buttons and the slider.
        let second = height == .compact && shown ? nil : model.secondSubtitles.text(atMs: model.positionMs)
        let underTop = SubtitlePlace.of(compactHeight: height == .compact, controlsShown: shown,
                                        chaptersShown: chaptersShown) == .top
        return Group {
            if first != nil || second != nil {
                SubtitleOverlay(first: first, second: second, style: model.subtitleStyle)
                    .frame(maxHeight: .infinity, alignment: underTop ? .top : .bottom)
                    .padding(.top, underTop ? upperHeight + 16 : 0)
                    .padding(.bottom, underTop ? 0 : raised + (sheetUp ? 48 : shown || chaptersShown ? lowerHeight + 16 : 24))
                    .padding(.trailing, covered)
            }
        }
    }

    private var status: some View {
        ZStack {
            switch seen {
            case .loading, .buffering:
                VStack(spacing: 12) {
                    ProgressView().controlSize(.large)
                    if slow {
                        Text(rebuffering || model.hasStarted ? Texts.loadingMore : Texts.preparingVideo)
                            .shadow(color: .black, radius: 3)
                            .accessibilityIdentifier("player-waiting")
                    }
                }
            case .waiting(let attempt, let maximum):
                VStack(spacing: 12) {
                    ProgressView().controlSize(.large)
                    Text(Texts.waking(attempt, of: maximum))
                }
            case .failed(let text):
                PlayerFailure(text: text) { model.retry() }
            case .playing, .paused:
                if shown && !sheetUp && !isScrubbing && !model.cardDue {
                    PlayerTransport(model: model, small: width == .compact && height != .compact,
                                    narrow: covered > 0) { touches += 1 }
                }
            }
        }
    }

    private var controls: some View {
        VStack(spacing: 0) {
            PlayerTopBar(model: model, pictureInPicture: pictureInPicture, crowded: height == .compact && covered > 0,
                         close: { dismiss() }) { open(.settings) }
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { upperHeight = $0 }
                .outOfSight(!shown)
            Spacer()
            PlayerBottomBar(model: model, open: panel, shown: shown, scrubbing: scrubbing, dragged: $dragged,
                            dragging: $dragging, touched: { touches += 1 }, choose: { choose($0) })
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { lowerHeight = $0 }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 12)
        .padding(.trailing, covered)
        .outOfSight(sheetUp)
        .allowsHitTesting(!settling)
    }

    private func sidePanel(_ shownPanel: PlayerPanel) -> some View {
        let shape = RoundedRectangle(cornerRadius: 28, style: .continuous)
        return PlayerPanelView(panel: shownPanel, model: model) { panel = nil }
            .frame(width: Self.panelWidth)
            // Touches between the rows stay in the panel.
            .background(Color.black.opacity(0.001))
            .clipShape(shape)
            // Darker than plain glass, so white words read over a bright picture.
            .glassEffect(.regular.tint(.black.opacity(0.15)), in: shape)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .trailing)
            .padding([.vertical, .trailing], Self.panelMargin)
            .transition(.move(edge: .trailing).combined(with: .opacity))
    }

    /// Dark where words lie on the video, so they are read on a bright picture too.
    private var shade: some View {
        LinearGradient(stops: [.init(color: .black.opacity(0.65), location: 0), .init(color: .black.opacity(0.2), location: 0.35),
                               .init(color: .black.opacity(0.2), location: 0.6), .init(color: .black.opacity(0.75), location: 1)],
                       startPoint: .top, endPoint: .bottom)
            .ignoresSafeArea()
            .allowsHitTesting(false)
    }

    private func open(_ wanted: PlayerPanel) {
        touches += 1
        chaptersShown = false
        panel = panel == wanted ? nil : wanted
    }

    private func openChapters() {
        touches += 1
        panel = nil
        chaptersShown = true
    }

    private func choose(_ button: PlayerButton) {
        switch button {
        case .episodes: open(.episodes)
        case .chapters: openChapters()
        case .audio: open(.audio)
        case .subtitles: open(.subtitles)
        case .speed: open(.speed)
        case .quality: open(.quality)
        case .next: model.playNext()
        }
    }

    /// A tap beside the chapters or a panel only closes them.
    private func closeOpened() -> Bool {
        guard chaptersShown || panel != nil else { return false }
        chaptersShown = false
        panel = nil
        return true
    }

    private func swiped(startY: Double, height: Double, moveX: Double, moveY: Double) {
        switch PlayerSwipe.of(startY: startY, height: height, moveX: moveX, moveY: moveY, chaptersOpen: chaptersShown,
                              hasChapters: !model.chapters.isEmpty) {
        case .openChapters: openChapters()
        case .closeChapters: chaptersShown = false
        case .closePlayer: dismiss()
        case nil: break
        }
    }
}

extension View {
    /// Out of sight and out of reach, but still in its place.
    func outOfSight(_ isOut: Bool) -> some View {
        opacity(isOut ? 0 : 1).allowsHitTesting(!isOut).accessibilityHidden(isOut)
    }
}
