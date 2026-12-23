import SwiftUI

@main
struct JularrApp: App {
    var body: some Scene {
        WindowGroup {
            let launch = DemoLaunch(arguments: ProcessInfo.processInfo.arguments)
            RootView(launch: launch)
                .preferredColorScheme(launch.appearance)
                .tint(Theme.accent)
        }
    }
}
