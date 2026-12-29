import SwiftUI

struct SpeedPanel: View {
    let model: PlayerModel

    var body: some View {
        List {
            Section {
                ForEach(PlayerSpeeds.offered(current: model.speed), id: \.self) { speed in
                    ChoiceRow(title: "\(speed.formatted())×", chosen: speed == model.speed) { model.chooseSpeed(speed) }
                }
            }
            .listRowBackground(PanelStyle.row)
        }
    }
}

struct QualityPanel: View {
    let model: PlayerModel

    var body: some View {
        List {
            Section {
                ForEach(PictureQuality.allCases, id: \.self) { quality in
                    ChoiceRow(title: Texts.qualityName(quality), chosen: quality == model.quality) {
                        model.chooseQuality(quality)
                    }
                }
            }
            .listRowBackground(PanelStyle.row)
        }
    }
}

/// Behind the gear: what has no button of its own.
struct SettingsPanel: View {
    let model: PlayerModel

    var body: some View {
        List {
            Section(Texts.pictureFormat) {
                ForEach(VideoFormat.allCases, id: \.self) { format in
                    ChoiceRow(title: Texts.formatName(format), chosen: format == model.format) { model.format = format }
                }
            }
            .listRowBackground(PanelStyle.row)
            episodes
            facts
        }
        .task(id: model.sessionID) { await model.loadFacts() }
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
            .listRowBackground(PanelStyle.row)
        }
        if model.item?.season != nil || model.item?.next != nil {
            Section {
                Toggle(Texts.autoplayNext, isOn: Binding(
                    get: { model.preferences.autoplayNext },
                    set: { on in model.changePreferences { $0.autoplayNext = on } }))
                    // The app's neutral accent is white in the dark and would hide the knob.
                    .tint(.green)
            }
            .listRowBackground(PanelStyle.row)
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
            .listRowBackground(PanelStyle.row)
        }
    }
}
