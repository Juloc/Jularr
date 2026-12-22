import SwiftUI

@main
struct JularrApp: App {
    var body: some Scene {
        WindowGroup {
            let launch = DemoLaunch(arguments: ProcessInfo.processInfo.arguments)
            RootView(launch: launch)
                .background { WindowAppearance(style: launch.appearance) }
                .tint(Theme.accent)
        }
    }
}

/// Gives the window the appearance asked for at launch, the way the system setting would. `preferredColorScheme`
/// would also pin the status bar, which then no longer turns light over a title picture.
private struct WindowAppearance: UIViewRepresentable {
    let style: UIUserInterfaceStyle

    func makeUIView(context: Context) -> Probe { Probe(style: style) }

    func updateUIView(_ view: Probe, context: Context) {}

    final class Probe: UIView {
        private let style: UIUserInterfaceStyle

        init(style: UIUserInterfaceStyle) {
            self.style = style
            super.init(frame: .zero)
        }

        required init?(coder: NSCoder) { nil }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            window?.overrideUserInterfaceStyle = style
        }
    }
}
