import AppKit
import Foundation

/// Persist / restore main window frame (Win RememberWindowBounds).
enum WindowFrameStore {
    private static let fileName = "window-frame.json"

    struct Frame: Codable {
        var x: Double
        var y: Double
        var width: Double
        var height: Double
    }

    static func save(from window: NSWindow) {
        // Never persist fullscreen geometry — restoring it breaks the next launch and
        // can poison AppKit's post-fullscreen frame restore (quit crash).
        if window.styleMask.contains(.fullScreen)
            || PlayerFullscreen.isFullscreen
            || PlayerFullscreen.isGeometryTransitioning { return }
        if window.occlusionState.contains(.visible) == false { return }

        let f = window.frame
        guard f.width >= 640, f.height >= 400 else { return }
        if looksLikeFullscreenFrame(f) { return }

        AppStorageStore.save(
            Frame(x: f.origin.x, y: f.origin.y, width: f.size.width, height: f.size.height),
            as: fileName
        )
    }

    @discardableResult
    static func restore(to window: NSWindow) -> Bool {
        guard let saved = AppStorageStore.load(fileName, as: Frame.self) else { return false }
        let rect = NSRect(x: saved.x, y: saved.y, width: max(640, saved.width), height: max(400, saved.height))
        if looksLikeFullscreenFrame(rect) {
            clear()
            return false
        }
        guard NSScreen.screens.contains(where: { $0.visibleFrame.intersects(rect) }) else {
            clear()
            return false
        }
        window.setFrame(rect, display: true)
        return true
    }

    static func clear() {
        let url = AppStorageStore.root.appendingPathComponent(fileName)
        try? FileManager.default.removeItem(at: url)
    }

    /// Roughly fills a screen (saved while fullscreen / maximized into screen bounds).
    private static func looksLikeFullscreenFrame(_ rect: NSRect) -> Bool {
        for screen in NSScreen.screens {
            let vis = screen.visibleFrame
            let frame = screen.frame
            // Exact screen frame (common when saving mid-fullscreen).
            if abs(rect.width - frame.width) < 2, abs(rect.height - frame.height) < 2,
               abs(rect.origin.x - frame.origin.x) < 2, abs(rect.origin.y - frame.origin.y) < 2 {
                return true
            }
            // Near-full visible area with origin near screen origin.
            if rect.width >= vis.width - 4, rect.height >= vis.height - 4,
               abs(rect.origin.x - vis.origin.x) < 8, abs(rect.origin.y - vis.origin.y) < 8 {
                return true
            }
        }
        return false
    }
}
