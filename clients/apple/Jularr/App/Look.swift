import SwiftUI
import UIKit

/// The viewer's accent and light or dark, set once around the whole app.
struct Look: ViewModifier {
    /// The demo's `-appearance`, which wins over the choice.
    let forced: ColorScheme?
    @AppStorage(AppearanceChoice.key) private var appearance = AppearanceChoice.automatic.rawValue
    @AppStorage(AccentChoice.key) private var accent = AccentChoice.neutral.rawValue

    func body(content: Content) -> some View {
        content
            // Nil for neutral leaves the system's black and white, the asset's accent.
            .tint(AccentChoice(stored: accent).tint)
            .background(WindowAppearance(style: style))
    }

    private var style: UIUserInterfaceStyle {
        switch forced {
        case .light?: return .light
        case .dark?: return .dark
        default: break
        }
        return switch AppearanceChoice(stored: appearance) {
        case .automatic: .unspecified
        case .light: .light
        case .dark: .dark
        }
    }
}

/// Light or dark on the window itself, so alerts and sheets get it too.
private struct WindowAppearance: UIViewRepresentable {
    let style: UIUserInterfaceStyle

    final class Probe: UIView {
        var style = UIUserInterfaceStyle.unspecified {
            didSet { window?.overrideUserInterfaceStyle = style }
        }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            window?.overrideUserInterfaceStyle = style
        }
    }

    func makeUIView(context: Context) -> Probe {
        let probe = Probe()
        probe.style = style
        return probe
    }

    func updateUIView(_ view: Probe, context: Context) {
        view.style = style
    }
}
