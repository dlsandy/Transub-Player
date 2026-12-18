import Foundation

/// Win `SubtitleFile.FindAllExistingSidecars` / preference-rank parity.
enum SidecarSubtitleDiscovery {
    struct Sidecar: Equatable {
        var path: String
        var tag: String
        var ext: String
    }

    /// Best same-folder (or Subs/字幕) sidecar, preference-ordered like Win.
    static func findPreferred(mediaPath: String) -> String? {
        findAll(mediaPath: mediaPath).first?.path
    }

    static func findAll(mediaPath: String) -> [Sidecar] {
        let mediaURL = URL(fileURLWithPath: mediaPath)
        let dir = mediaURL.deletingLastPathComponent().path
        let stem = mediaURL.deletingPathExtension().lastPathComponent
        guard !stem.isEmpty, FileManager.default.fileExists(atPath: dir) else { return [] }

        var found: [Sidecar] = []
        var seen = Set<String>()
        for searchDir in searchDirs(mediaDir: dir) {
            guard let entries = try? FileManager.default.contentsOfDirectory(atPath: searchDir) else { continue }
            for name in entries {
                let ext = (name as NSString).pathExtension
                guard isSidecarExtension(ext) else { continue }
                let full = (searchDir as NSString).appendingPathComponent(name)
                let nameNoExt = (name as NSString).deletingPathExtension
                guard isStemSidecarName(stem: stem, nameNoExt: nameNoExt) else { continue }
                let attrs = try? FileManager.default.attributesOfItem(atPath: full)
                let length = (attrs?[.size] as? NSNumber)?.int64Value ?? 0
                guard length > 40 else { continue }
                let key = full.lowercased()
                guard seen.insert(key).inserted else { continue }
                found.append(Sidecar(
                    path: full,
                    tag: sidecarTag(stem: stem, nameNoExt: nameNoExt),
                    ext: ext.lowercased()
                ))
            }
        }

        return found.sorted { a, b in
            let ra = preferenceRank(tag: a.tag, ext: a.ext)
            let rb = preferenceRank(tag: b.tag, ext: b.ext)
            if ra != rb { return ra < rb }
            let ea = extRank(a.ext)
            let eb = extRank(b.ext)
            if ea != eb { return ea < eb }
            let tc = a.tag.localizedCaseInsensitiveCompare(b.tag)
            if tc != .orderedSame { return tc == .orderedAscending }
            return a.path.localizedCaseInsensitiveCompare(b.path) == .orderedAscending
        }
    }

    private static func searchDirs(mediaDir: String) -> [String] {
        var dirs = [mediaDir]
        for name in ["Subs", "subs", "Subtitles", "subtitles", "字幕"] {
            let p = (mediaDir as NSString).appendingPathComponent(name)
            var isDir: ObjCBool = false
            if FileManager.default.fileExists(atPath: p, isDirectory: &isDir), isDir.boolValue {
                dirs.append(p)
            }
        }
        return dirs
    }

    private static func sidecarTag(stem: String, nameNoExt: String) -> String {
        if nameNoExt.caseInsensitiveCompare(stem) == .orderedSame { return "" }
        for sep in [".", "_", "-", " "] {
            let prefix = stem + sep
            if nameNoExt.lowercased().hasPrefix(prefix.lowercased()) {
                return String(nameNoExt.dropFirst(prefix.count))
            }
        }
        return ""
    }

    private static func isSidecarExtension(_ ext: String) -> Bool {
        let e = ext.lowercased()
        return e == "srt" || e == "ass" || e == "ssa" || e == "vtt"
    }

    private static func isStemSidecarName(stem: String, nameNoExt: String) -> Bool {
        if nameNoExt.caseInsensitiveCompare(stem) == .orderedSame { return true }
        if nameNoExt.lowercased().hasPrefix((stem + ".").lowercased()) { return true }
        for sep in ["_", "-", " "] {
            let prefix = stem + sep
            guard nameNoExt.lowercased().hasPrefix(prefix.lowercased()) else { continue }
            let rest = String(nameNoExt.dropFirst(prefix.count))
            if looksLikeLanguageTag(rest) { return true }
        }
        return false
    }

    private static let languageTagRegex = try? NSRegularExpression(
        pattern: #"^[a-z]{2,3}(-[a-z0-9]{2,8}){0,2}$"#
    )

    private static func looksLikeLanguageTag(_ rest: String) -> Bool {
        let trimmed = rest.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed.count <= 24 else { return false }
        let t = trimmed.lowercased().replacingOccurrences(of: "_", with: "-")
        let special: Set<String> = [
            "forced", "sdh", "cc", "hi", "default", "bilingual", "dual",
            "chs", "cht", "chi", "cn", "tw", "sc", "tc",
            "en", "eng", "es", "spa", "esp", "ja", "jp", "jpn", "ko", "kor", "zh",
        ]
        if special.contains(t) { return true }
        if t.hasPrefix("zh") { return true }
        if trimmed.contains("中") || trimmed.contains("简") || trimmed.contains("繁") || trimmed.contains("英") {
            return true
        }
        // ^[a-z]{2,3}(-[a-z0-9]{2,8}){0,2}$
        guard let regex = languageTagRegex else {
            return false
        }
        let range = NSRange(t.startIndex..<t.endIndex, in: t)
        return regex.firstMatch(in: t, range: range) != nil
    }

    private static func preferenceRank(tag: String, ext: String) -> Int {
        let t = tag.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let e = ext.lowercased()
        if t == "zh", e == "srt" || e == "ass" || e == "vtt" { return 0 }
        if t == "bilingual", e == "srt" || e == "ass" { return 10 }
        if t == "dual", e == "ass" { return 11 }
        if t.isEmpty, e == "srt" || e == "ass" || e == "vtt" { return 20 }
        if t == "zh-hant" { return 30 }
        if t.hasPrefix("zh") || ["chs", "cht", "chi", "cn", "tw", "sc", "tc"].contains(t) { return 40 }
        return 100
    }

    private static func extRank(_ ext: String) -> Int {
        switch ext.lowercased() {
        case "srt": return 0
        case "ass": return 1
        case "ssa": return 2
        case "vtt": return 3
        default: return 9
        }
    }
}
