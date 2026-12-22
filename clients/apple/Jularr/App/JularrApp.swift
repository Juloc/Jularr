import SwiftUI

@main
struct JularrApp: App {
    var body: some Scene {
        WindowGroup {
            RootView(launch: DemoLaunch(arguments: ProcessInfo.processInfo.arguments))
                .tint(Theme.accent)
        }
    }
}
