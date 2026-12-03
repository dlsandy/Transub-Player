import SwiftUI

/// Apple Silicon only. Intel Mac is unsupported.
@main
struct TransubPlayerMacApp: App {
    var body: some Scene {
        WindowGroup {
            ContentView()
                .preferredColorScheme(.dark)
        }
        .commands {
            CommandGroup(replacing: .newItem) {}
        }
    }
}
