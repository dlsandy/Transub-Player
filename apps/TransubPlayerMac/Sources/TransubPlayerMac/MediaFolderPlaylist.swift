import Foundation

/// Collect sibling media files when Win `AddSameFolderToPlaylist` is on.
enum MediaFolderPlaylist {
    private static let extensions: Set<String> = [
        "mkv", "mp4", "m4v", "mov", "webm", "avi", "wmv", "flv", "ts", "m2ts", "mts",
        "mpg", "mpeg", "ogv", "3gp", "rmvb", "asf", "m3u8",
    ]

    static func siblingsIncluding(path: String) -> [String]? {
        guard !path.contains("://") else { return nil }
        let url = URL(fileURLWithPath: path)
        let dir = url.deletingLastPathComponent()
        guard let files = try? FileManager.default.contentsOfDirectory(
            at: dir,
            includingPropertiesForKeys: nil,
            options: [.skipsHiddenFiles]
        ) else { return nil }

        let media = files
            .filter { extensions.contains($0.pathExtension.lowercased()) }
            .map(\.path)
            .sorted { ($0 as NSString).lastPathComponent.localizedStandardCompare(($1 as NSString).lastPathComponent) == .orderedAscending }

        guard media.count > 1 else { return nil }
        return media
    }
}
