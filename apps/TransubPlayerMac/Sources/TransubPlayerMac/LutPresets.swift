import Foundation

/// Small generated 3D LUT presets under Application Support/luts (Win `LutPresets` parity).
enum LutPresets {
    struct Preset: Identifiable, Equatable {
        var id: String
        var fileName: String
        var label: String
    }

    static let catalog: [Preset] = [
        Preset(id: "warm-cinema", fileName: "warm-cinema.cube", label: "暖调影院"),
        Preset(id: "cool-night", fileName: "cool-night.cube", label: "冷夜"),
        Preset(id: "vintage-film", fileName: "vintage-film.cube", label: "胶片"),
        Preset(id: "contrast-punch", fileName: "contrast-punch.cube", label: "对比冲击"),
        Preset(id: "soft-pastel", fileName: "soft-pastel.cube", label: "柔和"),
        Preset(id: "era-refresh", fileName: "era-refresh.cube", label: "旧作焕新"),
    ]

    private static let size = 17

    static var dir: URL {
        ensureInstalled()
        return SubtitleTrackResolver.defaultDataRoot().appendingPathComponent("luts", isDirectory: true)
    }

    static func ensureInstalled() {
        let root = SubtitleTrackResolver.defaultDataRoot().appendingPathComponent("luts", isDirectory: true)
        try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        for preset in catalog {
            let path = root.appendingPathComponent(preset.fileName)
            writeCubeIfChanged(path: path, title: preset.id, transform: transform(for: preset.id))
        }
    }

    static func path(forId id: String?) -> String? {
        guard let id, !id.isEmpty else { return nil }
        ensureInstalled()
        guard let preset = catalog.first(where: { $0.id.caseInsensitiveCompare(id) == .orderedSame }) else {
            return nil
        }
        let path = dir.appendingPathComponent(preset.fileName).path
        return FileManager.default.fileExists(atPath: path) ? path : nil
    }

    // MARK: - Transforms

    private typealias RgbTransform = (inout Double, inout Double, inout Double) -> Void

    private static func transform(for id: String) -> RgbTransform {
        switch id {
        case "warm-cinema": return warmCinema
        case "cool-night": return coolNight
        case "vintage-film": return vintageFilm
        case "contrast-punch": return contrastPunch
        case "soft-pastel": return softPastel
        case "era-refresh": return eraRefresh
        default: return { _, _, _ in }
        }
    }

    private static func warmCinema(r: inout Double, g: inout Double, b: inout Double) {
        r = softCurve(r); g = softCurve(g); b = softCurve(b)
        r = clamp01(r * 1.06 + 0.02)
        g = clamp01(g * 1.01 + 0.005)
        b = clamp01(b * 0.92)
    }

    private static func coolNight(r: inout Double, g: inout Double, b: inout Double) {
        r = softCurve(r); g = softCurve(g); b = softCurve(b)
        r = clamp01(r * 0.88)
        g = clamp01(g * 0.95 + 0.01)
        b = clamp01(b * 1.08 + 0.02)
        r = clamp01(r * 0.94)
        g = clamp01(g * 0.94)
        b = clamp01(b * 0.96)
    }

    private static func vintageFilm(r: inout Double, g: inout Double, b: inout Double) {
        let l = 0.2126 * r + 0.7152 * g + 0.0722 * b
        let sepR = clamp01(l * 1.15 + 0.05)
        let sepG = clamp01(l * 0.95 + 0.02)
        let sepB = clamp01(l * 0.70)
        r = clamp01(r * 0.45 + sepR * 0.55)
        g = clamp01(g * 0.45 + sepG * 0.55)
        b = clamp01(b * 0.40 + sepB * 0.60)
        r = softCurve(r); g = softCurve(g); b = softCurve(b)
    }

    private static func contrastPunch(r: inout Double, g: inout Double, b: inout Double) {
        r = punchCurve(r); g = punchCurve(g); b = punchCurve(b)
        let l = 0.2126 * r + 0.7152 * g + 0.0722 * b
        if l < 0.45 {
            b = clamp01(b + 0.02)
            r = clamp01(r - 0.01)
        } else {
            r = clamp01(r + 0.02)
            b = clamp01(b - 0.015)
        }
    }

    private static func softPastel(r: inout Double, g: inout Double, b: inout Double) {
        r = liftCompress(r); g = liftCompress(g); b = liftCompress(b)
        let l = 0.2126 * r + 0.7152 * g + 0.0722 * b
        let sat = 0.78
        r = clamp01(l + (r - l) * sat)
        g = clamp01(l + (g - l) * sat)
        b = clamp01(l + (b - l) * sat)
    }

    private static func eraRefresh(r: inout Double, g: inout Double, b: inout Double) {
        let l = 0.2126 * r + 0.7152 * g + 0.0722 * b
        r = clamp01(r * 0.80)
        g = clamp01(g * 0.99)
        b = clamp01(b * 1.26)
        var l2 = 0.2126 * r + 0.7152 * g + 0.0722 * b
        if l2 > 1e-6 {
            let gain = min(1.12, l / l2)
            r = clamp01(r * gain)
            g = clamp01(g * gain)
            b = clamp01(b * gain)
        }
        r = eraClearCurve(r); g = eraClearCurve(g); b = eraClearCurve(b)
        l2 = 0.2126 * r + 0.7152 * g + 0.0722 * b
        let sat = 1.06
        r = clamp01(l2 + (r - l2) * sat)
        g = clamp01(l2 + (g - l2) * sat)
        b = clamp01(l2 + (b - l2) * sat)
    }

    private static func eraClearCurve(_ x: Double) -> Double {
        var y = clamp01(x)
        let s = y * y * (3 - 2 * y)
        y = clamp01(y * 0.30 + s * 0.70)
        if y < 0.40 { y = y * (0.88 + y * 0.30) }
        return clamp01(y)
    }

    private static func softCurve(_ x: Double) -> Double {
        let v = clamp01(x)
        return clamp01(v * v * (3 - 2 * v) * 0.35 + v * 0.65)
    }

    private static func punchCurve(_ x: Double) -> Double {
        let v = clamp01(x)
        let s = v * v * (3 - 2 * v)
        return clamp01(v * 0.35 + s * 0.65)
    }

    private static func liftCompress(_ x: Double) -> Double {
        let v = clamp01(x)
        return clamp01(pow(v, 0.85) * 0.92 + 0.04)
    }

    private static func clamp01(_ v: Double) -> Double { min(1, max(0, v)) }

    private static func writeCubeIfChanged(path: URL, title: String, transform: RgbTransform) {
        let contents = buildCubeText(title: title, transform: transform)
        if let existing = try? String(contentsOf: path, encoding: .utf8), existing == contents {
            return
        }
        try? FileManager.default.createDirectory(
            at: path.deletingLastPathComponent(),
            withIntermediateDirectories: true
        )
        let tmp = path.appendingPathExtension("tmp")
        try? contents.write(to: tmp, atomically: true, encoding: .utf8)
        try? FileManager.default.removeItem(at: path)
        try? FileManager.default.moveItem(at: tmp, to: path)
    }

    private static func buildCubeText(title: String, transform: RgbTransform) -> String {
        var sb = "TITLE \"Transub Player / \(title)\"\n"
        sb += "LUT_3D_SIZE \(size)\n"
        sb += "# Generated preset — red varies fastest (IRIDAS)\n"
        let inv = 1.0 / Double(size - 1)
        for bi in 0..<size {
            for gi in 0..<size {
                for ri in 0..<size {
                    var r = Double(ri) * inv
                    var g = Double(gi) * inv
                    var b = Double(bi) * inv
                    transform(&r, &g, &b)
                    sb += String(format: "%.6f %.6f %.6f\n", r, g, b)
                }
            }
        }
        return sb
    }
}
