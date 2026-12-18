import Foundation

/// Centralized enable/disable rules for menus and chrome — keep Actions clickable only when valid.
@MainActor
extension PlayerSession {
    var hasMedia: Bool { mpv.mediaPath != nil }

    var canTogglePause: Bool { hasMedia || mpv.isRunning }

    var canStop: Bool { hasMedia }

    var canSeek: Bool { hasMedia && mpv.duration > 0 }

    var canMute: Bool { hasMedia || mpv.isRunning }

    var canChangeSpeed: Bool { hasMedia }

    var canScreenshot: Bool { hasMedia }

    var canFavorite: Bool { hasMedia }

    var canRecord: Bool { hasMedia || isRecording }

    var canStartLan: Bool { hasMedia }

    /// LAN toggle: start needs media; stop always allowed while running.
    var canToggleLan: Bool { lan.isRunning || hasMedia }

    var canRestartAsr: Bool {
        hasMedia
            && !usingExistingSub
            && settings.subtitleSourceKind == .live
    }

    var canChangeSubtitleMode: Bool {
        hasMedia && settings.subtitleSourceKind != .local
    }

    var canPlayPrevious: Bool {
        !playlist.items.isEmpty && playlist.activeIndex > 0
    }

    var canPlayNext: Bool {
        !playlist.items.isEmpty
            && playlist.activeIndex >= 0
            && playlist.activeIndex < playlist.items.count - 1
    }

    var canClearPlaylist: Bool { !playlist.items.isEmpty }

    var canClearRecent: Bool { !recent.items.isEmpty }

    func recentPathExists(_ path: String) -> Bool {
        FileManager.default.fileExists(atPath: path)
    }
}
