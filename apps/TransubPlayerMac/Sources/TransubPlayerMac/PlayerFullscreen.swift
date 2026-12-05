import AppKit
import SwiftUI

/// Toggle the key window into / out of macOS fullscreen.
enum PlayerFullscreen {
    static var isFullscreen: Bool {
        guard let window = NSApp.keyWindow ?? NSApp.windows.first else { return false }
        return window.styleMask.contains(.fullScreen)
    }

    static func toggle() {
        guard let window = NSApp.keyWindow ?? NSApp.windows.first else { return }
        window.toggleFullScreen(nil)
    }

    static func exitIfNeeded() {
        guard isFullscreen else { return }
        toggle()
    }
}

struct FullscreenKeyBridge: ViewModifier {
    func body(content: Content) -> some View {
        content
            .onKeyPress(.escape) {
                if PlayerFullscreen.isFullscreen {
                    PlayerFullscreen.exitIfNeeded()
                    return .handled
                }
                return .ignored
            }
    }
}
