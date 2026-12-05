import SwiftUI

/// Apple Silicon only. Intel Mac is unsupported.
@main
struct TransubPlayerMacApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var session = PlayerSession()

    var body: some Scene {
        WindowGroup {
            ContentView()
                .environmentObject(session)
                .environmentObject(session.engine)
                .environmentObject(session.mpv)
                .preferredColorScheme(.dark)
                .onAppear {
                    SignalTrap.install()
                    appDelegate.session = session
                    appDelegate.installTray(session: session)
                    if let path = Self.cliOpenPath() {
                        Task {
                            for _ in 0..<50 where !session.mpv.glReady {
                                try? await Task.sleep(nanoseconds: 40_000_000)
                            }
                            // Use openMany so playlist active item matches CLI file (avoids
                            // EOF jumping into a stale persisted queue).
                            await session.openMany([path])
                        }
                    }
                }
        }
        .defaultSize(width: 1100, height: 680)
        .commands {
            AppCommands(session: session)
        }
    }

    private static func cliOpenPath() -> String? {
        let args = CommandLine.arguments
        guard let idx = args.firstIndex(of: "--open"), args.indices.contains(idx + 1) else {
            return nil
        }
        return args[idx + 1]
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    var session: PlayerSession?
    private var terminating = false
    private let tray = TrayController()

    func applicationDidFinishLaunching(_ notification: Notification) {
        SignalTrap.install()
        BrandAssets.applyDockIcon()
    }

    func installTray(session: PlayerSession) {
        tray.install(
            show: {
                NSApp.activate(ignoringOtherApps: true)
                NSApp.windows.first?.makeKeyAndOrderFront(nil)
            },
            quit: {
                NSApp.terminate(nil)
            }
        )
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if terminating { return .terminateNow }
        terminating = true
        let client = session
        Task { @MainActor in
            await client?.shutdown()
            ProcessRegistry.killAll()
            tray.uninstall()
            NSApp.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        true
    }
}

extension Notification.Name {
    static let transubOpenMedia = Notification.Name("transubOpenMedia")
}
