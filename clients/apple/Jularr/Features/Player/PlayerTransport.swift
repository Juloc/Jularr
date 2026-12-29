import SwiftUI

/// Back, play or pause, and forward in the middle of the picture.
struct PlayerTransport: View {
    let model: PlayerModel
    /// A phone held upright has less room.
    let small: Bool
    /// The side panel is open.
    let narrow: Bool
    let touched: () -> Void

    private var side: CGFloat { small ? 56 : 64 }
    private var main: CGFloat { small ? 74 : 88 }
    private var gap: CGFloat { small || narrow ? 28 : 48 }

    var body: some View {
        GlassEffectContainer(spacing: 20) {
            HStack(spacing: gap) {
                round(Texts.back, "10.arrow.trianglehead.counterclockwise", side) {
                    model.seek(to: model.position - Double(TapCounter.backSeconds))
                }
                round(model.wantsPlay ? Texts.pause : Texts.play, model.wantsPlay ? "pause.fill" : "play.fill", main) {
                    model.toggle()
                }
                round(Texts.forward, "30.arrow.trianglehead.clockwise", side) {
                    model.seek(to: model.position + Double(TapCounter.forwardSeconds))
                }
            }
        }
    }

    private func round(_ label: String, _ name: String, _ diameter: CGFloat, action: @escaping () -> Void) -> some View {
        Button {
            touched()
            action()
        } label: {
            Image(systemName: name)
                .font(.system(size: diameter * 0.42, weight: .medium))
                .frame(width: diameter, height: diameter)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .glassEffect(.regular.interactive(), in: Circle())
        .accessibilityLabel(label)
    }
}
