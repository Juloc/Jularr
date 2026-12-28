import SwiftUI

/// Light or dark, and the colour of the small things. Both stay on this device.
struct AppearancePage: View {
    @AppStorage(AppearanceChoice.key) private var appearance = AppearanceChoice.automatic.rawValue
    @AppStorage(AccentChoice.key) private var accent = AccentChoice.neutral.rawValue

    var body: some View {
        Form {
            Section(Texts.appearanceMode) {
                Picker(Texts.appearanceMode, selection: $appearance) {
                    ForEach(AppearanceChoice.allCases, id: \.rawValue) { Text(Texts.appearanceName($0)).tag($0.rawValue) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
            }
            Section(Texts.accentColour) {
                HStack(spacing: 0) {
                    ForEach(AccentChoice.allCases, id: \.self) { swatch($0) }
                }
                .padding(.vertical, 6)
            }
        }
        .navigationTitle(Texts.appearance)
    }

    private func swatch(_ choice: AccentChoice) -> some View {
        let chosen = AccentChoice(stored: accent) == choice
        return Button { accent = choice.rawValue } label: {
            Circle()
                .fill(choice.tint ?? Theme.neutral)
                .frame(width: 32, height: 32)
                .padding(5)
                .overlay {
                    if chosen { Circle().strokeBorder(Theme.neutral, lineWidth: 2) }
                }
                .frame(maxWidth: .infinity, minHeight: 44)
                .contentShape(Rectangle())
        }
        // Without it the whole row would be one button.
        .buttonStyle(.borderless)
        .accessibilityLabel(Texts.accentName(choice))
        .accessibilityAddTraits(chosen ? .isSelected : [])
        .accessibilityIdentifier("accent-\(choice.rawValue)")
    }
}
