import SwiftUI
import UIKit

@main
struct JularrApp: App {
    var body: some Scene {
        WindowGroup {
            let launch = DemoLaunch(arguments: ProcessInfo.processInfo.arguments)
            RootView(launch: launch)
                .background(WindowAppearance(scheme: launch.appearance))
        }
    }
}

/// The demo's `-appearance` on the window itself, so alerts and sheets get it too.
private struct WindowAppearance: UIViewRepresentable {
    let scheme: ColorScheme?

    final class Probe: UIView {
        var style = UIUserInterfaceStyle.unspecified

        override func didMoveToWindow() {
            super.didMoveToWindow()
            if style != .unspecified { window?.overrideUserInterfaceStyle = style }
        }
    }

    func makeUIView(context: Context) -> Probe {
        let probe = Probe()
        probe.style = switch scheme {
        case .light?: .light
        case .dark?: .dark
        default: .unspecified
        }
        return probe
    }

    func updateUIView(_ view: Probe, context: Context) {}
}
