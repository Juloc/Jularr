import SwiftUI

/// Also the page of the app's settings, which leaves the rows as the system draws them.
struct SubtitleStylePage: View {
    @Binding var style: SubtitleStyle
    var rowFill: Color?

    var body: some View {
        Form {
            Picker(Texts.sizeTitle, selection: $style.size) {
                ForEach(SubtitleStyle.Size.allCases, id: \.self) { Text(Texts.sizeName($0)).tag($0) }
            }
            .pickerStyle(.inline)
            .listRowBackground(rowFill)
            Picker(Texts.colourTitle, selection: $style.colour) {
                ForEach(SubtitleStyle.Colour.allCases, id: \.self) { Text(Texts.colourName($0)).tag($0) }
            }
            .pickerStyle(.inline)
            .listRowBackground(rowFill)
            Section {
                Toggle(Texts.background, isOn: $style.background)
                    .tint(.green)
            }
            .listRowBackground(rowFill)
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
        List {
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
                .listRowBackground(PanelStyle.row)
            }
        }
        .navigationTitle(Texts.subtitleTiming)
    }
}
