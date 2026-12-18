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
            // Engine writes display.srt even when MT is down (source text) — pick it up for 译文 mode.
            if out.display == nil,
               let display = displaySibling(ofSource: source),
               FileManager.default.fileExists(atPath: display) {
                out.display = display
            }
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

    /// `stem.srt` → `stem.display.srt` (Core PreviewLayout.DisplaySrt).
    static func displaySibling(ofSource source: String) -> String? {
        guard source.lowercased().hasSuffix(".srt") else { return nil }
        return String(source.dropLast(4)) + ".display.srt"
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

        // Win SubtitleFile.FindAllExistingSidecars — Subs/字幕 + tag forms + preference rank.
        let sidecars = SidecarSubtitleDiscovery.findAll(mediaPath: mediaPath)
        for s in sidecars {
            let tag = s.tag.lowercased()
            if paths.dual == nil, tag == "dual" || tag == "bilingual" || tag == "bi" {
                paths.dual = s.path
            } else if paths.zh == nil,
                      tag == "zh" || tag.hasPrefix("zh")
                        || ["chs", "cht", "chi", "cn", "tw", "sc", "tc", "简体", "繁体"].contains(tag) {
                paths.zh = s.path
            } else if paths.source == nil,
                      tag.isEmpty || ["src", "en", "eng", "ja", "jp", "jpn", "ko", "kor", "source"].contains(tag) {
                paths.source = s.path
            }
        }
        // Prefer Win auto-pick as a catch-all when mode-specific slots stayed empty.
        if let preferred = sidecars.first?.path {
            if paths.zh == nil, paths.source == nil, paths.dual == nil {
                paths.source = preferred
            } else if paths.source == nil, paths.zh == nil {
                paths.source = preferred
            }
        }

        // Disk fallback for preview — only fill slots that sidecars left empty.
        let root = dataRoot ?? defaultDataRoot()
        let hash = mediaHash12(mediaPath)
        let fileStem = previewStem(mediaPath)
        let preview = root.appendingPathComponent("preview/\(hash)", isDirectory: true)
        if FileManager.default.fileExists(atPath: preview.path) {
            if paths.source == nil {
                paths.source = firstExisting([
                    preview.appendingPathComponent("\(fileStem).srt").path,
                ])
            }
            if paths.zh == nil {
                paths.zh = firstExisting([
                    preview.appendingPathComponent("\(fileStem).zh.preview.srt").path,
                    preview.appendingPathComponent("\(fileStem).display.srt").path,
                ])
            }
            if paths.dual == nil {
                paths.dual = firstExisting([
                    preview.appendingPathComponent("\(fileStem).dual.preview.srt").path,
                ])
            }
            if paths.display == nil {
                paths.display = firstExisting([
                    preview.appendingPathComponent("\(fileStem).display.srt").path,
                ])
            }
        }
        return paths
    }

    /// True when the preview folder has ASR output (not mere sidecars beside the media).
    static func hasReadyAsrPreview(mediaPath: String, dataRoot: URL? = nil) -> Bool {
        let root = dataRoot ?? defaultDataRoot()
        let hash = mediaHash12(mediaPath)
        let fileStem = previewStem(mediaPath)
        let preview = root.appendingPathComponent("preview/\(hash)", isDirectory: true)
        guard FileManager.default.fileExists(atPath: preview.path) else { return false }
        let done = preview.appendingPathComponent("asr.done").path
        if FileManager.default.fileExists(atPath: done) { return true }
        return firstExisting([
            preview.appendingPathComponent("\(fileStem).srt").path,
            preview.appendingPathComponent("\(fileStem).zh.preview.srt").path,
            preview.appendingPathComponent("\(fileStem).display.srt").path,
        ]) != nil
    }

    /// Preview-folder only. Sidecar discovery already ran at open; polling must not
    /// re-list the whole media directory.
    static func refreshPreview(mediaPath: String, into paths: Paths, dataRoot: URL? = nil) -> Paths {
        var out = paths
        let root = dataRoot ?? defaultDataRoot()
        let hash = mediaHash12(mediaPath)
        let fileStem = previewStem(mediaPath)
        let preview = root.appendingPathComponent("preview/\(hash)", isDirectory: true)
        guard FileManager.default.fileExists(atPath: preview.path) else { return out }
        if let source = firstExisting([preview.appendingPathComponent("\(fileStem).srt").path]) {
            out.source = source
        }
        if let zh = firstExisting([
            preview.appendingPathComponent("\(fileStem).zh.preview.srt").path,
            preview.appendingPathComponent("\(fileStem).display.srt").path,
        ]) {
            out.zh = zh
        }
        if let dual = firstExisting([preview.appendingPathComponent("\(fileStem).dual.preview.srt").path]) {
            out.dual = dual
        }
        if let display = firstExisting([preview.appendingPathComponent("\(fileStem).display.srt").path]) {
            out.display = display
        }
        return out
    }

    static func file(for mode: SubtitleDisplayMode, paths: Paths) -> String? {
        switch mode {
        // MT 未就绪时 Engine 只有原文 / display —— 译文模式必须回退，否则永远不 sub-add。
        case .zh: return paths.zh ?? paths.display ?? paths.source
        case .source: return paths.source ?? paths.display
        case .dual: return paths.dual ?? paths.zh ?? paths.display ?? paths.source
        case .off: return nil
        }
    }

    static func defaultDataRoot() -> URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/TransubPlayer", isDirectory: true)
    }

    /// Core `PreviewLayout.HasReadyAsr` — `asr.done` + non-trivial source SRT.
    static func hasReadyAsr(mediaPath: String, dataRoot: URL? = nil) -> Bool {
        let root = dataRoot ?? defaultDataRoot()
        let hash = mediaHash12(mediaPath)
        let stem = previewStem(mediaPath)
        let dir = root.appendingPathComponent("preview/\(hash)", isDirectory: true)
        let marker = dir.appendingPathComponent("asr.done").path
        let source = dir.appendingPathComponent("\(stem).srt").path
        guard FileManager.default.fileExists(atPath: marker),
              FileManager.default.fileExists(atPath: source) else { return false }
        let size = (try? FileManager.default.attributesOfItem(atPath: source)[.size] as? NSNumber)?.intValue ?? 0
        return size > 32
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

    private static func firstExisting(_ candidates: [String]) -> String? {
        for path in candidates where FileManager.default.fileExists(atPath: path) {
            return path
        }
        return nil
    }
}
