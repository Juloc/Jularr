import SwiftUI

/// The way out, what plays, and at the right AirPlay, the small window and the gear.
struct PlayerTopBar: View {
    let model: PlayerModel
    let pictureInPicture: PictureInPicture
    /// A side panel leaves a phone held sideways little room: the title keeps it, AirPlay and the small window wait.
    let crowded: Bool
    let close: () -> Void
    let settings: () -> Void

    @Environment(\.verticalSizeClass) private var height

    var body: some View {
        HStack(spacing: 12) {
            round(Texts.close, "xmark", action: close)
            VStack(alignment: .leading) {
                Text(model.title.name).font(.headline).lineLimit(height == .compact ? 1 : 2)
                Text(verbatim: model.line).font(.subheadline).foregroundStyle(.secondary).lineLimit(height == .compact ? 1 : 2)
            }
            Spacer(minLength: 0)
            if !crowded {
                RoutePicker()
                    .frame(width: 44, height: 44)
                    .glassEffect(.regular.interactive(), in: Circle())
                round(Texts.pip, "pip.enter") { pictureInPicture.start() }
            }
            round(Texts.settings, "gearshape", action: settings)
                .accessibilityIdentifier("player-settings")
        }
    }

    private func round(_ label: String, _ name: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: name)
                .font(.title3)
                .frame(width: 44, height: 44)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .glassEffect(.regular.interactive(), in: Circle())
        .accessibilityLabel(label)
    }
}
