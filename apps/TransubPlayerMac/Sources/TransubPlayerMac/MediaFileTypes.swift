import Foundation

/// Supported media extensions for playback and optional file associations (Win parity).
enum MediaFileTypes {
    static let videoExtensions: [String] = [
        ".mkv", ".mp4", ".webm", ".avi", ".mov", ".m4v", ".ts", ".m2ts",
        ".wmv", ".flv", ".mpg", ".mpeg", ".3gp", ".ogv",
    ]

    static let audioExtensions: [String] = [
        ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg", ".opus", ".wma", ".ape",
    ]

    /// Video + audio only (excludes playlists and subtitle sidecars).
    static var playbackExtensions: [String] {
        videoExtensions + audioExtensions
    }

    static func normalizeExtension(_ raw: String) -> String {
        var ext = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if ext.isEmpty { return "" }
        if !ext.hasPrefix(".") { ext = "." + ext }
        return ext
    }
}
