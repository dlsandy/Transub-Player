import AppKit
import SafeWindowGeometry
import SwiftUI

/// Player true fullscreen — covers the whole display (menu bar + Dock), without Spaces.
///
/// macOS Spaces `toggleFullScreen` / `exitFullScreenMode` aborts with embedded libmpv
/// OpenGL (`_reallySetFrame` during the Spaces exit transition). We therefore use a
/// borderless window on `screen.frame` plus `presentationOptions` to hide the menu bar
/// and Dock — same visual result as “真全屏”, safe with in-process GL.
enum PlayerFullscreen {
    static var isAppTerminating = false

    /// True while enter/leave is in progress — frame autosave and chrome must ignore this.
    private(set) static var isGeometryTransitioning = false

    private static var immersive = false
    private static var restoredFrame: NSRect?
    private static var restoredAspect: NSSize?
    private static var restoredStyleMask: NSWindow.StyleMask?
    private static var restoredPresentation: NSApplication.PresentationOptions?
    private static var restoredMovableByBackground = true
    private static var restoredHasShadow = true
    private static var preparedWindows = Set<ObjectIdentifier>()
    private static var transitionWatchdog: DispatchWorkItem?

    /// Suspend GL before resize / resume after.
    static var willBeginGeometryChange: (() -> Void)?
    static var didEndGeometryChange: (() -> Void)?
    /// Re-apply user aspect-ratio lock after leave (session provides).
    static var restoreAspectLock: (() -> Void)?

    private static func playerWindow() -> NSWindow? {
        if let main = NSApp.mainWindow, !main.isSheet { return main }
        return NSApp.windows.first { $0.canBecomeMain && !$0.isSheet && $0.isVisible }
    }

    static var isFullscreen: Bool {
        if immersive || isGeometryTransitioning { return true }
        guard let window = playerWindow() else { return false }
        return window.styleMask.contains(.fullScreen)
    }

    static func prepareWindowIfNeeded(_ window: NSWindow) {
        let id = ObjectIdentifier(window)
        // Always re-assert collectionBehavior + zoom-button wiring (SwiftUI may rebuild chrome).
        TransubDisableSpacesFullscreen(window)
        guard !preparedWindows.contains(id) else { return }
        preparedWindows.insert(id)
        installZoomButtonObserverIfNeeded()
    }

    private static var zoomObserverInstalled = false

    private static func installZoomButtonObserverIfNeeded() {
        guard !zoomObserverInstalled else { return }
        zoomObserverInstalled = true
        NotificationCenter.default.addObserver(
            forName: Notification.Name(rawValue: "TransubZoomButtonClickedNotification"),
            object: nil,
            queue: .main
        ) { note in
            guard let window = note.object as? NSWindow else {
                toggle()
                return
            }
            // Green button → our true fullscreen toggle (never AppKit zoom / Spaces).
            prepareWindowIfNeeded(window)
            toggle()
        }
    }

    static func toggle() {
        DispatchQueue.main.async {
            guard !isAppTerminating else { return }
            guard !isGeometryTransitioning else { return }
            guard let window = playerWindow(), window.isVisible else { return }
            prepareWindowIfNeeded(window)

            // Never call AppKit exitFullScreenMode — it aborts with embedded libmpv GL.
            if window.styleMask.contains(.fullScreen) {
                NSLog("[Transub] Spaces fullscreen active — refuse AppKit exit")
                return
            }

            if immersive {
                leaveImmersive(window)
            } else {
                enterImmersive(window)
            }
        }
    }

    static func exitIfNeeded() {
        DispatchQueue.main.async {
            guard !isAppTerminating else { return }
            guard !isGeometryTransitioning else { return }
            guard immersive, let window = playerWindow(), window.isVisible else { return }
            leaveImmersive(window)
        }
    }

    // MARK: - Enter / leave (borderless + presentation — not Spaces)

    private static func enterImmersive(_ window: NSWindow) {
        guard let screen = window.screen ?? NSScreen.main else { return }
        beginTransition()
        restoredFrame = window.frame
        restoredAspect = window.aspectRatio
        restoredStyleMask = window.styleMask
        restoredPresentation = NSApp.presentationOptions
        restoredMovableByBackground = window.isMovableByWindowBackground
        restoredHasShadow = window.hasShadow

        willBeginGeometryChange?()
        TransubClearWindowAspectRatio(window)

        // Borderless + full display frame. Menu bar/Dock hidden via presentationOptions
        // (a normal titled window cannot cover the menu bar even at screen.frame).
        window.styleMask = .borderless
        window.hasShadow = false
        window.isMovableByWindowBackground = false
        _ = TransubSafeSetWindowFrame(window, screen.frame)
        applyFullscreenPresentation()
        window.makeKeyAndOrderFront(nil)

        immersive = true
        finishTransition(notifyFullscreen: true) {}
    }

    private static func leaveImmersive(_ window: NSWindow) {
        beginTransition()
        willBeginGeometryChange?()
        TransubClearWindowAspectRatio(window)

        // Restore menu bar / Dock before shrinking the window.
        restorePresentation()
        restoreWindowChrome(window)

        let fallback: NSRect = {
            if let screen = window.screen ?? NSScreen.main {
                var f = screen.visibleFrame
                f.size.width = min(1100, f.size.width * 0.85)
                f.size.height = min(680, f.size.height * 0.85)
                f.origin.x = screen.visibleFrame.midX - f.size.width / 2
                f.origin.y = screen.visibleFrame.midY - f.size.height / 2
                return f
            }
            return NSRect(x: 100, y: 100, width: 1100, height: 680)
        }()
        let target = sanitizedRestoreFrame(restoredFrame) ?? fallback
        _ = TransubSafeSetWindowFrame(window, target)
        restoredFrame = nil
        immersive = false
        TransubDisableSpacesFullscreen(window)

        finishTransition(notifyFullscreen: false) {
            DispatchQueue.main.async {
                restoreAspectLock?()
            }
        }
    }

    private static func applyFullscreenPresentation() {
        // Hide menu bar + Dock only. Avoid sticky options (disableProcessSwitching etc.).
        NSApp.presentationOptions = [.hideMenuBar, .hideDock]
    }

    private static func restorePresentation() {
        NSApp.presentationOptions = restoredPresentation ?? []
        restoredPresentation = nil
    }

    private static func restoreWindowChrome(_ window: NSWindow) {
        let mask = restoredStyleMask
            ?? [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
        restoredStyleMask = nil
        window.styleMask = mask
        window.hasShadow = restoredHasShadow
        window.isMovableByWindowBackground = restoredMovableByBackground
    }

    private static func beginTransition() {
        isGeometryTransitioning = true
        transitionWatchdog?.cancel()
        let watchdog = DispatchWorkItem {
            if isGeometryTransitioning {
                NSLog("[Transub] geometry transition watchdog — forcing end")
                // If we were leaving / stuck, never leave the session without menu bar.
                if !immersive {
                    restorePresentation()
                }
                forceEndTransition(notifyFullscreen: immersive)
            }
        }
        transitionWatchdog = watchdog
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5, execute: watchdog)
    }

    private static func finishTransition(notifyFullscreen: Bool, afterGL: @escaping () -> Void) {
        DispatchQueue.main.async {
            DispatchQueue.main.async {
                completeTransition(notifyFullscreen: notifyFullscreen, afterGL: afterGL)
            }
        }
    }

    private static func forceEndTransition(notifyFullscreen: Bool) {
        completeTransition(notifyFullscreen: notifyFullscreen, afterGL: {})
    }

    private static func completeTransition(notifyFullscreen: Bool, afterGL: @escaping () -> Void) {
        transitionWatchdog?.cancel()
        transitionWatchdog = nil
        defer {
            isGeometryTransitioning = false
            NotificationCenter.default.post(
                name: .transubImmersiveFullscreenChanged,
                object: notifyFullscreen
            )
        }
        didEndGeometryChange?()
        afterGL()
    }

    private static func sanitizedRestoreFrame(_ frame: NSRect?) -> NSRect? {
        guard var f = frame, f.width >= 640, f.height >= 400 else { return nil }
        // Reject frames that look like fullscreen / maximized displays.
        for screen in NSScreen.screens {
            let vis = screen.visibleFrame
            let full = screen.frame
            if abs(f.width - vis.width) < 4, abs(f.height - vis.height) < 4 {
                return nil
            }
            if abs(f.width - full.width) < 4, abs(f.height - full.height) < 4 {
                return nil
            }
        }
        if !NSScreen.screens.contains(where: { $0.visibleFrame.intersects(f) }) {
            if let screen = NSScreen.main {
                f.origin.x = screen.visibleFrame.midX - f.width / 2
                f.origin.y = screen.visibleFrame.midY - f.height / 2
            }
        }
        return f
    }
}

extension Notification.Name {
    static let transubImmersiveFullscreenChanged = Notification.Name("transubImmersiveFullscreenChanged")
}

struct FullscreenKeyBridge: ViewModifier {
    @EnvironmentObject private var session: PlayerSession

    func body(content: Content) -> some View {
        content
            .onAppear {
                let s = session
                PlayerFullscreen.willBeginGeometryChange = {
                    s.mpv.beginWindowGeometryTransition()
                }
                PlayerFullscreen.didEndGeometryChange = {
                    s.mpv.endWindowGeometryTransition()
                }
                PlayerFullscreen.restoreAspectLock = {
                    s.applyWindowAspectLock(s.settings.lockWindowAspectRatio)
                }
                if let window = NSApp.mainWindow ?? NSApp.windows.first(where: { $0.canBecomeMain }) {
                    PlayerFullscreen.prepareWindowIfNeeded(window)
                }
            }
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { note in
                guard let window = note.object as? NSWindow, isPlayerWindow(window) else { return }
                PlayerFullscreen.prepareWindowIfNeeded(window)
            }
            .onKeyPress(.escape) {
                if session.isFullscreen || PlayerFullscreen.isFullscreen {
                    session.exitFullscreenIfNeeded()
                    return .handled
                }
                if session.isHoldingForSubtitles {
                    session.skipSubtitleWait()
                    return .handled
                }
                return .ignored
            }
            .onReceive(NotificationCenter.default.publisher(for: .transubImmersiveFullscreenChanged)) { note in
                let on = (note.object as? Bool) ?? PlayerFullscreen.isFullscreen
                session.isFullscreen = on
                session.showChrome()
            }
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.didEnterFullScreenNotification)) { note in
                guard isPlayerWindow(note.object as? NSWindow) else { return }
                session.isFullscreen = true
                session.showChrome()
            }
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.didExitFullScreenNotification)) { note in
                guard isPlayerWindow(note.object as? NSWindow) else { return }
                session.mpv.endWindowGeometryTransition()
                session.isFullscreen = false
                session.showChrome()
            }
            .onReceive(NotificationCenter.default.publisher(for: NSWindow.willEnterFullScreenNotification)) { note in
                guard let window = note.object as? NSWindow, isPlayerWindow(window) else { return }
                TransubDisableSpacesFullscreen(window)
            }
    }

    private func isPlayerWindow(_ window: NSWindow?) -> Bool {
        guard let window, !window.isSheet else { return false }
        return window.canBecomeMain || window.isMainWindow || window.isKeyWindow
    }
}
