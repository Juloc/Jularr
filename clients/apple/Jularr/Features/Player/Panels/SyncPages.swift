import SwiftUI

/// Shift and tempo of the sound, fitted at two places where it drifts. Every change is a new session, once the
/// touches stop.
struct AudioSyncPage: View {
    let model: PlayerModel

    var body: some View {
        let sync = model.shownSync
        List {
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
            .listRowBackground(PanelStyle.row)
            Section {
                Picker(Texts.matchTempo, selection: Binding(get: { sync.tempo }, set: {
                    model.chooseSync(AudioSync(offsetMs: model.shownSync.offsetMs, tempo: $0))
                })) {
                    ForEach(tempos(with: sync.tempo), id: \.self) { Text(verbatim: Texts.tempoPreset($0)).tag($0) }
                }
            }
            .listRowBackground(PanelStyle.row)
            twoPlaces
            Section {
                Toggle(Texts.rememberSync, isOn: Binding(get: { model.remembersSync }, set: { model.rememberSync($0) }))
                    // The app's neutral accent is white in the dark and would hide the knob.
                    .tint(.green)
                Button(Texts.reset) { model.resetSync() }
            }
            .listRowBackground(PanelStyle.row)
        }
        .navigationTitle(Texts.adjustAudio)
    }

    private var twoPlaces: some View {
        Section {
            if let first = model.firstSyncPoint {
                Button {
                    model.matchSync()
                } label: {
                    LabeledContent(Texts.twoApply, value: TimeText.clock(seconds: Int(first.videoMs / 1000)))
                }
                Button(Texts.twoRestart) { model.restartSyncPoints() }
            } else {
                Button(Texts.twoMark) { model.markSync() }
            }
        } header: {
            Text(Texts.twoPlaces)
        } footer: {
            Text(hint)
        }
        .listRowBackground(PanelStyle.row)
    }

    private var hint: String {
        if model.firstSyncPoint == nil { return Texts.twoStep1 }
        return switch model.syncProblem {
        case .tooClose: Texts.twoTooClose
        case .doesNotFit: Texts.twoNoFit
        default: Texts.twoStep2
        }
    }

    private func tempos(with current: Double) -> [Double] {
        AudioSync.presets.contains(current) ? AudioSync.presets : AudioSync.presets + [current]
    }
}
