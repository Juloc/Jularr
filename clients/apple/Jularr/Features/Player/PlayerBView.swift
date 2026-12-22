import AVKit
import SwiftUI

/// Variant B: our own controls from Apple's glass buttons, in the same places as Apple's player.
struct PlayerBView: View {
    private let title: Title
    private let scrubbing: Bool
    @State private var model: PlayerModel
    @State private var pictureInPicture = PictureInPicture()
    @State private var controlsShown = true
    @State private var dragging = false
    @State private var audio = "Deutsch"
    @State private var subtitle = Texts.off
    @State private var speed = 1.0
    @Environment(\.dismiss) private var dismiss

    /// Demo chapters; the server delivers the real ones, like preview pictures, audio and subtitles.
    private let chapters: [(name: String, at: Double)] = [("Vorspann", 0), ("Ankunft", 90), ("Im Restaurant", 210), ("Der Angriff", 360), ("Abspann", 540)]

    init(title: Title, scrubbing: Bool) {
        self.title = title
        self.scrubbing = scrubbing
        _model = State(initialValue: PlayerModel(title: title))
    }

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            VideoLayer(player: model.player, pictureInPicture: pictureInPicture)
                .ignoresSafeArea()
                .onTapGesture { controlsShown.toggle() }
            if controlsShown {
                Color.black.opacity(0.25).ignoresSafeArea().allowsHitTesting(false)
                VStack(spacing: 0) {
                    top
                    Spacer()
                    center
                    Spacer()
                    bottom
                }
                .padding(.horizontal, 20)
                .padding(.vertical, 12)
            }
        }
        .foregroundStyle(.white)
        .tint(.white)
        .environment(\.colorScheme, .dark)
        .statusBarHidden()
        .onAppear { model.start() }
        .onDisappear { model.stop() }
    }

    private var top: some View {
        HStack(spacing: 12) {
            round(Texts.close, "xmark") { dismiss() }
            VStack(alignment: .leading) {
                Text(title.name).font(.headline)
                Text(title.resume?.label ?? String(title.year)).font(.subheadline).foregroundStyle(.secondary)
            }
            Spacer()
            RoutePicker()
                .frame(width: 44, height: 44)
                .glassEffect(.regular.interactive(), in: Circle())
            round(Texts.pip, "pip.enter") { pictureInPicture.start() }
        }
    }

    private var center: some View {
        GlassEffectContainer(spacing: 40) {
            HStack(spacing: 48) {
                round(Texts.back, "10.arrow.trianglehead.counterclockwise") { model.seek(to: model.position - 10) }
                Button { model.toggle() } label: {
                    Image(systemName: model.playing ? "pause.fill" : "play.fill")
                        .font(.largeTitle)
                        .frame(width: 56, height: 56)
                }
                .buttonStyle(.glass)
                .buttonBorderShape(.circle)
                .accessibilityLabel(model.playing ? Texts.pause : Texts.play)
                round(Texts.forward, "10.arrow.trianglehead.clockwise") { model.seek(to: model.position + 10) }
            }
        }
        .controlSize(.large)
    }

    private var bottom: some View {
        VStack(spacing: 8) {
            HStack {
                Spacer()
                Button(Texts.skipIntro) { model.seek(to: model.position + 85) }
                    .buttonStyle(.glass)
                    .controlSize(.large)
            }
            if scrubbing || dragging { preview }
            Slider(value: Binding(get: { model.position }, set: { model.seek(to: $0) }), in: 0...model.duration) {
                Text(Texts.chapters)
            } ticks: {
                SliderTickContentForEach(chapters.map(\.at), id: \.self) { SliderTick($0) }
            } onEditingChanged: { dragging = $0 }
            HStack(spacing: 10) {
                Text(verbatim: "\(TimeText.clock(seconds: Int(model.position))) / \(TimeText.clock(seconds: Int(model.duration)))")
                    .font(.subheadline.monospacedDigit())
                Spacer()
                menus
            }
        }
    }

    private var menus: some View {
        HStack(spacing: 10) {
            Menu {
                ForEach(chapters, id: \.at) { chapter in
                    Button("\(chapter.name) · \(TimeText.clock(seconds: Int(chapter.at)))") { model.seek(to: chapter.at) }
                }
            } label: { symbol(Texts.chapters, "list.bullet") }
            Menu {
                Picker(Texts.audio, selection: $audio) {
                    ForEach(["Deutsch", "Japanisch", "Englisch"], id: \.self) { Text($0).tag($0) }
                }
            } label: { symbol(Texts.audio, "waveform") }
            Menu {
                Picker(Texts.subtitles, selection: $subtitle) {
                    ForEach([Texts.off, "Deutsch", "Englisch"], id: \.self) { Text($0).tag($0) }
                }
            } label: { symbol(Texts.subtitles, "captions.bubble") }
            Menu {
                Picker(Texts.speed, selection: $speed) {
                    ForEach([0.5, 1.0, 1.25, 1.5, 2.0], id: \.self) { Text(verbatim: "\($0.formatted())×").tag($0) }
                }
            } label: { symbol(Texts.speed, "speedometer") }
        }
        .buttonStyle(.glass)
        .buttonBorderShape(.circle)
        .onChange(of: speed) { _, value in model.player.defaultRate = Float(value); if model.playing { model.player.rate = Float(value) } }
    }

    /// The preview picture while scrubbing. The demo uses the title picture instead of the server's sheet.
    private var preview: some View {
        HStack(spacing: 0) {
            Spacer().frame(maxWidth: .infinity)
            VStack(spacing: 4) {
                RemoteImage(url: title.backdropURL)
                    .frame(width: 160, height: 90)
                    .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                Text(verbatim: TimeText.clock(seconds: Int(model.position))).font(.caption.monospacedDigit())
            }
            Spacer().frame(maxWidth: .infinity)
        }
    }

    private func symbol(_ label: String, _ name: String) -> some View {
        Image(systemName: name)
            .frame(width: 26, height: 26)
            .accessibilityLabel(label)
    }

    private func round(_ label: String, _ name: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: name)
                .font(.title3)
                .frame(width: 30, height: 30)
        }
        .buttonStyle(.glass)
        .buttonBorderShape(.circle)
        .accessibilityLabel(label)
    }
}
