import SwiftUI

/// The sound tracks, then the fitting of the sound.
struct AudioPanel: View {
    let model: PlayerModel

    var body: some View {
        List {
            Section {
                ForEach(Array(model.tracks.audio.enumerated()), id: \.element.key) { index, track in
                    ChoiceRow(title: Texts.track(track, number: index + 1), detail: track.channels.map { Texts.channels($0) },
                              chosen: track.key == model.audioKey) { model.chooseAudio(track.key) }
                        .accessibilityIdentifier("audio-\(track.key)")
                }
            }
            .listRowBackground(PanelStyle.row)
            Section {
                NavigationLink(Texts.adjustAudio, value: PanelPage.adjust)
                    .accessibilityIdentifier("panel-adjust")
            }
            .listRowBackground(PanelStyle.row)
        }
    }
}

/// Off and the tracks, then a second language, the look and the timing.
struct SubtitlePanel: View {
    let model: PlayerModel

    var body: some View {
        let subtitles = model.tracks.subtitles
        let offered = SecondSubtitle.offered(subtitles, first: model.subtitleKey)
        List {
            Section {
                ChoiceRow(title: Texts.off, chosen: model.subtitleKey == nil) { model.chooseSubtitle(nil) }
                    .accessibilityIdentifier("subtitle-off")
                ForEach(Array(subtitles.enumerated()), id: \.element.key) { index, track in
                    ChoiceRow(title: Texts.track(track, number: index + 1), chosen: track.key == model.subtitleKey) {
                        model.chooseSubtitle(track.key)
                    }
                    .accessibilityIdentifier("subtitle-\(track.key)")
                }
            }
            .listRowBackground(PanelStyle.row)
            if !offered.isEmpty {
                Section(Texts.secondSubtitle) {
                    ChoiceRow(title: Texts.off, chosen: model.secondSubtitleKey == nil) { model.chooseSecondSubtitle(nil) }
                        .accessibilityIdentifier("second-off")
                    ForEach(Array(offered.enumerated()), id: \.element.key) { index, track in
                        ChoiceRow(title: Texts.track(track, number: index + 1),
                                  chosen: track.key == model.secondSubtitleKey) { model.chooseSecondSubtitle(track.key) }
                            .accessibilityIdentifier("second-\(track.key)")
                    }
                }
                .listRowBackground(PanelStyle.row)
            }
            Section {
                NavigationLink(Texts.look, value: PanelPage.style)
                    .accessibilityIdentifier("panel-style")
                if model.subtitleKey != nil {
                    NavigationLink(Texts.subtitleTiming, value: PanelPage.shift)
                        .accessibilityIdentifier("panel-shift")
                }
            }
            .listRowBackground(PanelStyle.row)
        }
    }
}
