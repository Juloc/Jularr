import SwiftUI

/// Shift and tempo of the sound. Every change is a new session, once the touches stop.
struct AudioSyncPage: View {
    let model: PlayerModel

    var body: some View {
        let sync = model.shownSync
        Form {
            Section {
                // Apple's stepper repeats while it is held.
                Stepper {
                    LabeledContent(Texts.shift, value: ShiftText.milliseconds(Int64(sync.offsetMs)))
                } onIncrement: {
                    model.chooseSync(model.shownSync.shifted(1))
                } onDecrement: {
                    model.chooseSync(model.shownSync.shifted(-1))
                }
            }
            Section {
                Picker(Texts.matchTempo, selection: Binding(get: { sync.tempo }, set: {
                    model.chooseSync(AudioSync(offsetMs: model.shownSync.offsetMs, tempo: $0))
                })) {
                    ForEach(tempos(with: sync.tempo), id: \.self) { Text(verbatim: Texts.tempoPreset($0)).tag($0) }
                }
                .pickerStyle(.inline)
            }
            Section {
                Button(Texts.reset) { model.resetSync() }
            }
        }
        .navigationTitle(Texts.audioSync)
    }

    private func tempos(with current: Double) -> [Double] {
        AudioSync.presets.contains(current) ? AudioSync.presets : AudioSync.presets + [current]
    }
}

struct SubtitleStylePage: View {
    let model: PlayerModel

    var body: some View {
        @Bindable var model = model
        Form {
            Picker(Texts.sizeTitle, selection: $model.subtitleStyle.size) {
                ForEach(SubtitleStyle.Size.allCases, id: \.self) { Text(Texts.sizeName($0)).tag($0) }
            }
            .pickerStyle(.inline)
            Picker(Texts.colourTitle, selection: $model.subtitleStyle.colour) {
                ForEach(SubtitleStyle.Colour.allCases, id: \.self) { Text(Texts.colourName($0)).tag($0) }
            }
            .pickerStyle(.inline)
            Section {
                Toggle(Texts.background, isOn: $model.subtitleStyle.background)
                    .tint(.green)
            }
        }
        .navigationTitle(Texts.subtitleStyle)
    }
}

/// A shift for each subtitle that is shown.
struct SubtitleTimingPage: View {
    let model: PlayerModel

    var body: some View {
        let shown = [model.subtitleKey, model.secondSubtitleKey].compactMap { key in
            model.tracks.subtitles.first { $0.key == key }
        }
        Form {
            ForEach(Array(shown.enumerated()), id: \.element.key) { index, track in
                Section(Texts.track(track, number: index + 1)) {
                    Stepper {
                        LabeledContent(Texts.shift, value: ShiftText.milliseconds(track.offsetMs))
                    } onIncrement: {
                        model.shiftSubtitle(track.key, 1)
                    } onDecrement: {
                        model.shiftSubtitle(track.key, -1)
                    }
                    Button(Texts.reset) { model.resetSubtitleShift(track.key) }
                }
            }
        }
        .navigationTitle(Texts.subtitleTiming)
    }
}
