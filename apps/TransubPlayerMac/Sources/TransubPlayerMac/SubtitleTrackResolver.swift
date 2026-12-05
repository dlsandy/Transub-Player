import CryptoKit
import Foundation

/// Resolve external sidecars + preview disk layout.
/// Preview hash/stem/filenames **must** match Core `PreviewLayout` / `TranslateTargetCodes`.
/// Prefer Engine-emitted `path` from frontier events over re-deriving when available.
enum SubtitleTrackResolver {
    struct Paths {
        var source: String?
        var zh: String?
        var dual: String?
        var display: String?
    }

    /// Overlay Engine artifact paths (protocol `path`) onto disk/sidecar discovery.
    static func mergeEngineArtifacts(
        into paths: Paths,
        source: String?,
        translated: String?,
        dual: String? = nil
    ) -> Paths {
        var out = paths
        if let source, FileManager.default.fileExists(atPath: source) {
            out.source = source
        }
        if let translated, FileManager.default.fileExists(atPath: translated) {
            out.zh = translated
            out.display = translated
            if let derived = dualSibling(ofTranslated: translated),
               FileManager.default.fileExists(atPath: derived) {
                out.dual = derived
            }
        }
        if let dual, FileManager.default.fileExists(atPath: dual) {
            out.dual = dual
        } else if out.dual == nil, let source = out.source,
                  let derived = dualSibling(ofSource: source),
                  FileManager.default.fileExists(atPath: derived) {
            out.dual = derived
        }
        return out
    }

    /// Core `PreviewLayout.DualSiblingOfTranslated` — `*.zh.preview.srt` → `*.dual.preview.srt`.
    static func dualSibling(ofTranslated translated: String) -> String? {
        let marker = ".preview.srt"
        guard translated.lowercased().hasSuffix(marker) else { return nil }
        let withoutPreview = String(translated.dropLast(marker.count))
        guard let dot = withoutPreview.lastIndex(of: ".") else { return nil }
        return String(withoutPreview[..<dot]) + ".dual.preview.srt"
    }

    /// Core `PreviewLayout.DualSiblingOfSource` — `stem.srt` → `stem.dual.preview.srt`.
    static func dualSibling(ofSource source: String) -> String? {
        guard source.lowercased().hasSuffix(".srt") else { return nil }
        return String(source.dropLast(4)) + ".dual.preview.srt"
    }

    static func resolve(mediaPath: String, dataRoot: URL? = nil) -> Paths {
        var paths = Paths()
        let mediaURL = URL(fileURLWithPath: mediaPath)
        let stem = mediaURL.deletingPathExtension().path

        paths.source = firstExisting(sidecarCandidates(stem: stem, kinds: [
            "", ".src", ".en", ".ja", ".ko", ".source",
        ]))
        paths.zh = firstExisting(sidecarCandidates(stem: stem, kinds: [
            ".zh", ".chs", ".zh-Hans", ".zh-CN", ".cn", ".chi",
        ]))
        paths.dual = firstExisting(sidecarCandidates(stem: stem, kinds: [
            ".dual", ".bilingual", ".bi",
        ]))

        // Disk fallback for preview — naming mirrors Core PreviewLayout (last resort vs Engine path).
        let root = dataRoot ?? defaultDataRoot()
        let hash = mediaHash12(mediaPath)
        let fileStem = previewStem(mediaPath)
        let preview = root.appendingPathComponent("preview/\(hash)", isDirectory: true)
        if FileManager.default.fileExists(atPath: preview.path) {
            paths.source = firstExisting([
                preview.appendingPathComponent("\(fileStem).srt").path,
                paths.source,
            ].compactMap { $0 })
            paths.zh = firstExisting([
                preview.appendingPathComponent("\(fileStem).zh.preview.srt").path,
                preview.appendingPathComponent("\(fileStem).display.srt").path,
                paths.zh,
            ].compactMap { $0 })
            paths.dual = firstExisting([
                preview.appendingPathComponent("\(fileStem).dual.preview.srt").path,
                paths.dual,
            ].compactMap { $0 })
            paths.display = firstExisting([
                preview.appendingPathComponent("\(fileStem).display.srt").path,
            ])
        }
        return paths
    }

    static func file(for mode: SubtitleDisplayMode, paths: Paths) -> String? {
        switch mode {
        case .zh: return paths.zh ?? paths.display
        case .source: return paths.source
        case .dual: return paths.dual ?? paths.zh ?? paths.source
        case .off: return nil
        }
    }

    static func defaultDataRoot() -> URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/TransubPlayer", isDirectory: true)
    }

    /// Matches Core PreviewLayout.HashName (SHA1 of lowercased path, first 12 hex chars).
    static func mediaHash12(_ path: String) -> String {
        let data = Data(path.lowercased().utf8)
        let digest = Insecure.SHA1.hash(data: data)
        return digest.prefix(6).map { String(format: "%02X", $0) }.joined()
    }

    /// Matches Core PreviewLayout.Stem.
    private static func previewStem(_ path: String) -> String {
        if path.contains("://") { return "stream" }
        let stem = URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
        return stem.isEmpty ? "media" : stem
    }

    /// Prefer SRT, then ASS/SSA for each language tag.
    private static func sidecarCandidates(stem: String, kinds: [String]) -> [String] {
        var out: [String] = []
        for kind in kinds {
            out.append(stem + kind + ".srt")
            out.append(stem + kind + ".ass")
            out.append(stem + kind + ".ssa")
        }
        return out
    }

    private static func firstExisting(_ candidates: [String]) -> String? {
        for path in candidates where FileManager.default.fileExists(atPath: path) {
            return path
        }
        return nil
    }
}
