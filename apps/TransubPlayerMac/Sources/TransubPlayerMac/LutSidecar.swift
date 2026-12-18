import Foundation

/// Win `LutSidecar.Find` — same-stem `.cube` / `.3dl` / `.hald` next to media (or LUTs/).
enum LutSidecar {
    private static let extensions = [".cube", ".3dl", ".hald", ".hald.png"]
    private static let subFolders = ["", "LUTs", "luts", "Lut", "lut"]

    static func find(mediaPath: String) -> String? {
        guard !mediaPath.contains("://") else { return nil }
        let mediaURL = URL(fileURLWithPath: mediaPath)
        let dir = mediaURL.deletingLastPathComponent().path
        let stem = mediaURL.deletingPathExtension().lastPathComponent
        guard !stem.isEmpty else { return nil }

        for sub in subFolders {
            let folder = sub.isEmpty ? dir : (dir as NSString).appendingPathComponent(sub)
            var isDir: ObjCBool = false
            guard FileManager.default.fileExists(atPath: folder, isDirectory: &isDir), isDir.boolValue else {
                continue
            }
            for ext in extensions {
                let candidate = (folder as NSString).appendingPathComponent(stem + ext)
                if FileManager.default.fileExists(atPath: candidate) {
                    return candidate
                }
            }
        }
        return nil
    }

    /// Prefer media-folder LUT when auto-sidecar is on; else settings path.
    static func resolve(mediaPath: String?, settingsLut: String, autoSidecar: Bool) -> String? {
        if autoSidecar, let mediaPath, let found = find(mediaPath: mediaPath) {
            return found
        }
        if !settingsLut.isEmpty, FileManager.default.fileExists(atPath: settingsLut) {
            return settingsLut
        }
        return nil
    }
}
