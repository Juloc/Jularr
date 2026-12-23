import SwiftUI

enum SettingsPage: Hashable { case audioSync, subtitleStyle, subtitleTiming }

/// Apple's form over the running video, with the rows that apply to it.
struct PlayerSettingsView: View {
    let model: PlayerModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                picture
                sound
                episodes
                facts
            }
            .navigationTitle(Texts.settings)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                // Not the confirming place: its filled button would be white on white.
                ToolbarItem(placement: .cancellationAction) {
                    Button(Texts.close, systemImage: "xmark") { dismiss() }
                }
            }
            .navigationDestination(for: SettingsPage.self) { page in
                switch page {
                case .audioSync: AudioSyncPage(model: model)
                case .subtitleStyle:
                    SubtitleStylePage(style: Binding(get: { model.subtitleStyle }, set: { model.subtitleStyle = $0 }))
                case .subtitleTiming: SubtitleTimingPage(model: model)
                }
            }
        }
        .task(id: model.sessionID) { await model.loadFacts() }
    }

    private var picture: some View {
        Section {
            Picker(Texts.pictureQuality, selection: Binding(get: { model.quality }, set: { model.chooseQuality($0) })) {
                ForEach(PictureQuality.allCases, id: \.self) { Text(Texts.qualityName($0)).tag($0) }
            }
            Picker(Texts.speed, selection: Binding(get: { model.speed }, set: { model.chooseSpeed($0) })) {
                ForEach(PlayerSpeeds.offered(current: model.speed), id: \.self) {
                    Text(verbatim: "\($0.formatted())×").tag($0)
                }
            }
            Picker(Texts.pictureFormat, selection: Binding(get: { model.format }, set: { model.format = $0 })) {
                ForEach(VideoFormat.allCases, id: \.self) { Text(Texts.formatName($0)).tag($0) }
            }
        }
    }

    @ViewBuilder private var sound: some View {
        let subtitles = model.tracks.subtitles
        if !model.tracks.audio.isEmpty || !subtitles.isEmpty {
            Section {
                if !model.tracks.audio.isEmpty {
                    NavigationLink(Texts.audioSync, value: SettingsPage.audioSync)
                        .accessibilityIdentifier("settings-sync")
                }
                if !subtitles.isEmpty {
                    NavigationLink(Texts.subtitleStyle, value: SettingsPage.subtitleStyle)
                        .accessibilityIdentifier("settings-style")
                }
                if model.subtitleKey != nil {
                    NavigationLink(Texts.subtitleTiming, value: SettingsPage.subtitleTiming)
                    let offered = SecondSubtitle.offered(subtitles, first: model.subtitleKey)
                    if !offered.isEmpty { second(offered) }
                }
            }
        }
    }

    private func second(_ offered: [PlaybackTrack]) -> some View {
        Picker(Texts.secondSubtitle,
               selection: Binding(get: { model.secondSubtitleKey }, set: { model.chooseSecondSubtitle($0) })) {
            Text(Texts.off).tag(String?.none)
            ForEach(Array(offered.enumerated()), id: \.element.key) { index, track in
                Text(verbatim: Texts.track(track, number: index + 1)).tag(String?.some(track.key))
            }
        }
    }

    @ViewBuilder private var episodes: some View {
        let hasIntro = model.markers.contains { $0.kind == .intro || $0.kind == .recap }
        let hasCredits = model.markers.contains { $0.kind == .credits || $0.kind == .preview }
        if hasIntro || hasCredits {
            Section(Texts.introAndCredits) {
                if hasIntro {
                    skip(Texts.intro, model.preferences.introSkip) { mode in
                        model.changePreferences { $0.introSkip = mode }
                    }
                }
                if hasCredits {
                    skip(Texts.credits, model.preferences.outroSkip) { mode in
                        model.changePreferences { $0.outroSkip = mode }
                    }
                }
            }
        }
        if model.item?.season != nil || model.item?.next != nil {
            Section {
                Toggle(Texts.autoplayNext, isOn: Binding(
                    get: { model.preferences.autoplayNext },
                    set: { on in model.changePreferences { $0.autoplayNext = on } }))
                    // The app's neutral accent is white in the dark and would hide the knob.
                    .tint(.green)
            }
        }
    }

    private func skip(_ label: String, _ mode: SkipMode, choose: @escaping @MainActor (SkipMode) -> Void) -> some View {
        Picker(label, selection: Binding(get: { mode }, set: { choose($0) })) {
            ForEach([SkipMode.off, .button, .automatic], id: \.self) { Text(Texts.skipModeName($0)).tag($0) }
        }
    }

    @ViewBuilder private var facts: some View {
        if let facts = model.facts {
            Section {
                ForEach(Texts.factRows(facts)) { row in
                    LabeledContent(row.label, value: row.value)
                }
            }
        }
    }
}
