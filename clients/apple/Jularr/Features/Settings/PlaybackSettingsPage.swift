import SwiftUI

/// Loading, unreachable or the form, for the two pages of the profile's playback choices.
private struct PreferencesForm<Content: View>: View {
    let model: PreferencesModel
    @ViewBuilder var content: (PlaybackPreferences) -> Content

    var body: some View {
        Group {
            if let preferences = model.preferences {
                Form { content(preferences) }
            } else if let failure = model.failure {
                EmptyPage(text: failure == .forbidden ? Texts.notAllowed : Texts.settingsUnreachable, image: "wifi.exclamationmark",
                          action: Texts.tryAgain) { Task { await model.load() } }
            } else {
                ProgressView()
            }
        }
        .alert(model.notice ?? "", isPresented: Binding(get: { model.notice != nil }, set: { if !$0 { model.notice = nil } })) {
            Button(Texts.ok, role: .cancel) {}
        }
    }
}

struct PlaybackSettingsPage: View {
    let model: PreferencesModel

    var body: some View {
        PreferencesForm(model: model) { preferences in
            Section {
                Toggle(Texts.autoplayNext, isOn: Binding(
                    get: { preferences.autoplayNext },
                    set: { on in model.change { $0.autoplayNext = on } }))
                    // The neutral accent is white in the dark and would hide the knob.
                    .tint(.green)
            }
            Section(Texts.introAndCredits) {
                skip(Texts.intro, preferences.introSkip) { mode in model.change { $0.introSkip = mode } }
                skip(Texts.credits, preferences.outroSkip) { mode in model.change { $0.outroSkip = mode } }
            }
            Section {
                Picker(Texts.playbackSpeed, selection: Binding(
                    get: { preferences.speed },
                    set: { speed in model.change { $0.speed = speed } })) {
                    ForEach(PlayerSpeeds.offered(current: preferences.speed), id: \.self) {
                        Text(verbatim: "\($0.formatted())×").tag($0)
                    }
                }
            }
        }
    }

    private func skip(_ label: String, _ mode: SkipMode, choose: @escaping @MainActor (SkipMode) -> Void) -> some View {
        Picker(label, selection: Binding(get: { mode }, set: { choose($0) })) {
            ForEach([SkipMode.off, .button, .automatic], id: \.self) { Text(Texts.skipModeName($0)).tag($0) }
        }
    }
}

struct LanguageSettingsPage: View {
    let model: PreferencesModel

    /// The server's languages as the TV app offers them.
    private static let offered = ["de", "en", "ja", "es", "fr", "it", "ko"]
    /// The server's subtitle modes: off, forced only, for foreign speech, always.
    private static let modes = [1, 2, 4, 3]

    var body: some View {
        PreferencesForm(model: model) { preferences in
            Section(Texts.audio) {
                language(preferences.audioLanguage, none: Texts.originalAudio) { code in
                    model.change { $0.audioLanguage = code }
                }
            }
            Section(Texts.subtitles) {
                language(preferences.subtitleLanguage, none: Texts.sameAsApp) { code in
                    model.change { $0.subtitleLanguage = code }
                }
                Picker(Texts.subtitleWhen, selection: Binding(
                    get: { preferences.subtitleModeTypeId },
                    set: { mode in model.change { $0.subtitleModeTypeId = mode } })) {
                    ForEach(Self.modes, id: \.self) { Text(Texts.subtitleModeName($0)).tag($0) }
                }
                NavigationLink(Texts.subtitleLook, value: SettingsRoute.subtitleStyle)
                    .accessibilityIdentifier("settings-subtitleStyle")
            }
        }
    }

    /// `none` is the choice without a language of its own.
    private func language(_ chosen: String?, none: String, choose: @escaping @MainActor (String?) -> Void) -> some View {
        // A language set elsewhere stays on offer.
        let codes = chosen.map { Self.offered.contains($0) ? Self.offered : Self.offered + [$0] } ?? Self.offered
        return Picker(Texts.language, selection: Binding(get: { chosen }, set: { choose($0) })) {
            Text(verbatim: none).tag(String?.none)
            ForEach(codes, id: \.self) { code in
                Text(verbatim: [Flags.text([Language.code(code)]), Texts.languageName(code)]
                    .filter { !$0.isEmpty }.joined(separator: " "))
                    .tag(String?.some(code))
            }
        }
        .pickerStyle(.navigationLink)
    }
}

/// The player's page of the subtitle look, on what this device keeps.
struct StoredSubtitleStylePage: View {
    @State private var style = SubtitleStyle.stored(in: .standard)

    var body: some View {
        SubtitleStylePage(style: $style)
            .onChange(of: style) { style.store(in: .standard) }
    }
}
