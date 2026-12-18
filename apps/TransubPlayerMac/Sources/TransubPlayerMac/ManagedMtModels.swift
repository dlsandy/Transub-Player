import Foundation

/// Local MT GGUF catalog — mirrors Engine `ManagedLlmCatalog` / Win `TranslateModels`.
enum ManagedMtModels {
    static let translateGemma4B = "translategemma-4b-q4"
    static let murasaki4B = "murasaki-4b-iq4xs"

    struct Spec: Identifiable, Equatable {
        var id: String
        var label: String
        var hint: String
        var fileName: String
        var sizeHint: String
        var altFileNames: [String]
    }

    static let selectable: [Spec] = [
        Spec(
            id: translateGemma4B,
            label: "TranslateGemma 4B Q4",
            hint: "通用字幕翻译（推荐）",
            fileName: "translategemma-4b-it-Q4_K_M.gguf",
            sizeHint: "约 2.5 GB",
            altFileNames: [
                "translategemma-4b-it.Q4_K_M.gguf",
                "translategemma-4b-it-q4_k_m.gguf",
                "translategemma-4b-it-Q4_K_S.gguf",
                "translategemma-4b-it-Q5_K_M.gguf",
            ]
        ),
        Spec(
            id: murasaki4B,
            label: "Murasaki 4B IQ4_XS",
            hint: "日→中 ACGN 语境（仅日源）",
            fileName: "Murasaki-4B-v0.3.IQ4_XS.gguf",
            sizeHint: "约 2.5 GB",
            altFileNames: [
                "Murasaki-4B-v0.3-IQ4_XS.gguf",
                "murasaki-4b-v0.3.iq4_xs.gguf",
                "murasaki-4b-v0.3-iq4_xs.gguf",
            ]
        ),
    ]

    static func normalize(_ raw: String?) -> String {
        let id = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if id.isEmpty { return translateGemma4B }
        if id.localizedCaseInsensitiveContains("murasaki") { return murasaki4B }
        return translateGemma4B
    }

    static func spec(for raw: String?) -> Spec {
        let id = normalize(raw)
        return selectable.first { $0.id == id } ?? selectable[0]
    }

    static var modelsDir: URL {
        SubtitleTrackResolver.defaultDataRoot()
            .appendingPathComponent("advanced-llm", isDirectory: true)
            .appendingPathComponent("models", isDirectory: true)
    }

    static var runtimeDir: URL {
        SubtitleTrackResolver.defaultDataRoot()
            .appendingPathComponent("advanced-llm", isDirectory: true)
            .appendingPathComponent("runtime", isDirectory: true)
    }

    private static var runtimeCache: (at: Date, value: Bool)?
    private static var ggufCache: [String: (at: Date, value: Bool)] = [:]
    private static let cacheTTL: TimeInterval = 2

    static func invalidateInstallCache() {
        runtimeCache = nil
        ggufCache.removeAll()
    }

    static func hasLlamaRuntime() -> Bool {
        if let runtimeCache, Date().timeIntervalSince(runtimeCache.at) < cacheTTL {
            return runtimeCache.value
        }
        let value = scanLlamaRuntime()
        runtimeCache = (Date(), value)
        return value
    }

    private static func scanLlamaRuntime() -> Bool {
        let name = "llama-server"
        let direct = runtimeDir.appendingPathComponent(name)
        if FileManager.default.isExecutableFile(atPath: direct.path)
            || FileManager.default.fileExists(atPath: direct.path) {
            return true
        }
        guard let en = FileManager.default.enumerator(at: runtimeDir, includingPropertiesForKeys: nil) else {
            return false
        }
        for case let url as URL in en where url.lastPathComponent == name {
            return true
        }
        return false
    }

    static func isGgufInstalled(_ raw: String?) -> Bool {
        let key = normalize(raw)
        if let hit = ggufCache[key], Date().timeIntervalSince(hit.at) < cacheTTL {
            return hit.value
        }
        let value = scanGgufInstalled(raw)
        ggufCache[key] = (Date(), value)
        return value
    }

    private static func scanGgufInstalled(_ raw: String?) -> Bool {
        let s = spec(for: raw)
        let minBytes = Int64(Double(2490) * 1024 * 1024 * 0.7)
        let names = [s.fileName] + s.altFileNames
        for name in names {
            let url = modelsDir.appendingPathComponent(name)
            guard let attrs = try? FileManager.default.attributesOfItem(atPath: url.path),
                  let size = attrs[.size] as? NSNumber else { continue }
            if size.int64Value >= minBytes { return true }
        }
        // Family fallback
        guard let files = try? FileManager.default.contentsOfDirectory(at: modelsDir, includingPropertiesForKeys: [.fileSizeKey]) else {
            return false
        }
        let needle = s.id == murasaki4B ? "murasaki" : "translategemma"
        for f in files where f.pathExtension.lowercased() == "gguf" {
            let name = f.lastPathComponent.lowercased()
            guard name.contains(needle) else { continue }
            if needle == "translategemma", name.contains("12b") || name.contains("9b") || name.contains("27b") {
                continue
            }
            let size = (try? f.resourceValues(forKeys: [.fileSizeKey]).fileSize).map(Int64.init) ?? 0
            if size >= minBytes { return true }
        }
        return false
    }

    static func isReady(_ raw: String?) -> Bool {
        hasLlamaRuntime() && isGgufInstalled(raw)
    }
}
