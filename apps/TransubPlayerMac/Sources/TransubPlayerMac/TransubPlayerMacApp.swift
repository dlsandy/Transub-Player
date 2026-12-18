import AppKit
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
                    DispatchQueue.main.async {
                        if let window = NSApp.windows.first(where: { $0.canBecomeMain }) {
                            // Block Spaces fullscreen / AppKit zoom (green button) — both
                            // abort or freeze with embedded libmpv OpenGL. Immersive only.
                            PlayerFullscreen.prepareWindowIfNeeded(window)
                            if session.settings.rememberWindowBounds {
                                _ = WindowFrameStore.restore(to: window)
                            }
                            session.applyWindowAspectLock(session.settings.lockWindowAspectRatio)
                            appDelegate.observeWindowFrame(window, session: session)
                        }
                        session.applyLanShareOnLaunchIfNeeded()
                    }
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
    private var frameObservers: [NSObjectProtocol] = []
    private var frameSaveTask: Task<Void, Never>?

    func applicationDidFinishLaunching(_ notification: Notification) {
        SignalTrap.install()
        BrandAssets.applyDockIcon()
    }

    func observeWindowFrame(_ window: NSWindow, session: PlayerSession) {
        for obs in frameObservers {
            NotificationCenter.default.removeObserver(obs)
        }
        frameObservers.removeAll()
        let scheduleSave: () -> Void = { [weak self, weak session, weak window] in
            guard let self, let session, let window else { return }
            // Immersive / geometry transition / Spaces — never rewrite the windowed frame.
            if window.styleMask.contains(.fullScreen)
                || PlayerFullscreen.isFullscreen
                || PlayerFullscreen.isGeometryTransitioning { return }
            self.frameSaveTask?.cancel()
            self.frameSaveTask = Task { @MainActor in
                try? await Task.sleep(nanoseconds: 400_000_000)
                guard !Task.isCancelled, session.settings.rememberWindowBounds else { return }
                guard !window.styleMask.contains(.fullScreen),
                      !PlayerFullscreen.isFullscreen,
                      !PlayerFullscreen.isGeometryTransitioning else { return }
                WindowFrameStore.save(from: window)
            }
        }
        let resize = NotificationCenter.default.addObserver(
            forName: NSWindow.didResizeNotification,
            object: window,
            queue: .main
        ) { _ in scheduleSave() }
        let move = NotificationCenter.default.addObserver(
            forName: NSWindow.didMoveNotification,
            object: window,
            queue: .main
        ) { _ in scheduleSave() }
        frameObservers = [resize, move]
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
            // Freeze GL first so AppKit fullscreen teardown does not race redraw.
            client?.mpv.suspendRendering()
            PlayerFullscreen.isAppTerminating = true
            // Borderless FS hides the menu bar via presentationOptions — always restore.
            NSApp.presentationOptions = []
            PlayerFullscreen.exitIfNeeded()
            // Prefer stopping playback before tearing down the engine.
            await client?.shutdown()
            await Task.detached(priority: .userInitiated) {
                ProcessRegistry.killAll()
            }.value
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
