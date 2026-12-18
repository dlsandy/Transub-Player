import Foundation

/// Maps preference (+ optional frame metrics) to grade params and optional built-in LUT id.
enum SceneToneMapper {
    struct Result: Equatable {
        var grade: ColorGradeParams
        var lutId: String?
    }

    static func map(
        preference: SceneTonePreference,
        metrics: SceneToneMetrics?,
        intensity: SceneToneIntensity = .medium
    ) -> Result {
        var grade = baseline(preference)
        var lutId = defaultLut(preference, metrics: metrics)
        if let metrics {
            applyMetrics(preference: preference, metrics: metrics, grade: &grade, lutId: &lutId)
        }
        scaleIntensity(&grade, intensity)
        grade.normalize()
        clampLook(preference: preference, grade: &grade)
        return Result(grade: grade, lutId: lutId)
    }

    static func metricsChangedEnough(previous: SceneToneMetrics?, next: SceneToneMetrics) -> Bool {
        guard let previous else { return true }
        return abs(previous.medianL - next.medianL) >= 7
            || abs(previous.warmthCast - next.warmthCast) >= 3.5
            || abs(previous.stdL - next.stdL) >= 5
            || abs(previous.meanChroma - next.meanChroma) >= 6
            || abs(previous.sharpnessVar - next.sharpnessVar) >= 90
    }

    static func gradeChangedEnough(previous: ColorGradeParams?, next: ColorGradeParams) -> Bool {
        guard let previous else { return true }
        return abs(previous.brightness - next.brightness) >= 3
            || abs(previous.contrast - next.contrast) >= 3
            || abs(previous.saturation - next.saturation) >= 3
            || abs(previous.temperature - next.temperature) >= 3
            || abs(previous.shadows - next.shadows) >= 4
            || abs(previous.highlights - next.highlights) >= 4
            || abs(previous.sharpness - next.sharpness) >= 4
            || abs(previous.gamma - next.gamma) >= 3
    }

    static func describeScene(_ m: SceneToneMetrics) -> String {
        if m.warmthCast > 6 && m.medianL < 48 { return "暗黄" }
        if m.warmthCast > 6 { return "偏黄" }
        if m.warmthCast < -5 { return "偏冷" }
        if m.medianL < 36 { return "暗场" }
        if m.medianL > 64 { return "亮场" }
        if m.stdL < 20 { return "平淡" }
        return "中性"
    }

    private static func scaleIntensity(_ g: inout ColorGradeParams, _ intensity: SceneToneIntensity) {
        let f = intensity.factor
        guard abs(f - 1.0) >= 0.01 else { return }
        func s(_ v: Int) -> Int { Int((Double(v) * f).rounded()) }
        g.brightness = s(g.brightness)
        g.contrast = s(g.contrast)
        g.saturation = s(g.saturation)
        g.gamma = s(g.gamma)
        g.hue = s(g.hue)
        g.temperature = s(g.temperature)
        g.shadows = s(g.shadows)
        g.highlights = s(g.highlights)
        g.sharpness = s(g.sharpness)
    }

    private static func baseline(_ preference: SceneTonePreference) -> ColorGradeParams {
        switch preference {
        case .vivid:
            return ColorGradeParams(contrast: 12, saturation: 14, shadows: 4, highlights: -4, sharpness: 8)
        case .cinematic:
            return ColorGradeParams(contrast: 8, saturation: 4, temperature: 8, shadows: 6, highlights: -6, sharpness: 4)
        case .film:
            return ColorGradeParams(contrast: 4, saturation: -6, gamma: 4, temperature: 10, shadows: 8, highlights: -4)
        case .atmosphere:
            return ColorGradeParams(contrast: -4, saturation: -12, temperature: -4, shadows: 12, highlights: -2, sharpness: -4)
        case .eraRefresh:
            return ColorGradeParams(
                contrast: 18, saturation: 2, gamma: -2, temperature: -12,
                shadows: -8, highlights: -8, sharpness: 34
            )
        case .bright:
            return ColorGradeParams(brightness: 10, contrast: 6, saturation: 2, gamma: 4, shadows: 14, highlights: -2)
        case .warm:
            return ColorGradeParams(contrast: 4, saturation: 6, temperature: 14, shadows: 6, highlights: -4, sharpness: 2)
        case .cool:
            return ColorGradeParams(contrast: 6, saturation: 2, temperature: -14, shadows: 4, highlights: -6, sharpness: 4)
        case .anime:
            return ColorGradeParams(contrast: 10, saturation: 16, gamma: -2, shadows: 4, highlights: -6, sharpness: 12)
        case .natural:
            return ColorGradeParams(contrast: 4, saturation: 2, shadows: 6, highlights: -4)
        }
    }

    private static func defaultLut(_ preference: SceneTonePreference, metrics: SceneToneMetrics?) -> String? {
        switch preference {
        case .vivid, .anime: return "contrast-punch"
        case .cinematic, .warm: return "warm-cinema"
        case .film: return "vintage-film"
        case .atmosphere: return (metrics?.medianL ?? 50) < 38 ? "cool-night" : "soft-pastel"
        case .eraRefresh: return "era-refresh"
        case .bright: return "soft-pastel"
        case .cool: return "cool-night"
        case .natural: return nil
        }
    }

    private static func applyMetrics(
        preference: SceneTonePreference,
        metrics m: SceneToneMetrics,
        grade g: inout ColorGradeParams,
        lutId: inout String?
    ) {
        if m.medianL < 42 {
            let liftCap = preference == .eraRefresh ? 4.0 : 16.0
            let lift = clamp((48 - m.medianL) * (preference == .eraRefresh ? 0.28 : 0.7), 0, liftCap)
            g.brightness = softAdd(g.brightness, Int(lift.rounded()))
        } else if m.medianL > 60 && (m.p95L > 90 || m.highlightClip > 0.02) {
            g.brightness = softAdd(g.brightness, -Int(clamp((m.medianL - 54) * 0.45, 3, 14).rounded()))
        }

        if preference == .eraRefresh {
            if m.shadowClip > 0.025 {
                g.shadows = softAdd(g.shadows, 6)
            } else if m.stdL < 22 || m.p5L > 12 {
                g.shadows = softAdd(g.shadows, -4)
            }
        } else if m.p5L < 15 || m.shadowClip > 0.005 {
            let shadows = clamp((15 - m.p5L) * 1.4 + m.shadowClip * 70, 3, 16)
            g.shadows = softAdd(g.shadows, Int((shadows * 0.45).rounded()))
        }

        if m.p95L > 90 || m.highlightClip > 0.02 {
            let hi = clamp((m.p95L - 88) * 1.6 + m.highlightClip * 70, 4, 24)
            g.highlights = softAdd(g.highlights, -Int((hi * 0.5).rounded()))
        }

        if m.stdL < 22 {
            let cap = preference == .eraRefresh ? 20.0 : 16.0
            let mul = preference == .eraRefresh ? 1.15 : 0.9
            g.contrast = softAdd(g.contrast, Int(clamp((24 - m.stdL) * mul, 0, cap).rounded()))
        } else if m.stdL > 34 {
            g.contrast = softAdd(g.contrast, -Int(clamp((m.stdL - 30) * 0.5, 0, 10).rounded()))
        }

        if m.meanChroma < 18 {
            g.saturation = softAdd(g.saturation, Int(clamp((20 - m.meanChroma) * 0.9, 2, 14).rounded()))
        } else if m.meanChroma > 32 && preference != .vivid {
            g.saturation = softAdd(g.saturation, -Int(clamp((m.meanChroma - 30) * 0.5, 0, 8).rounded()))
        }

        if abs(m.warmthCast) > 2.5 {
            let cool = -m.warmthCast * (preference == .eraRefresh ? 1.35 : 1.0)
            g.temperature = softAdd(g.temperature, Int(clamp(cool, -22, 18).rounded()))
        }

        if preference == .eraRefresh {
            if m.meanChroma > 28 { g.saturation = softAdd(g.saturation, -4) }
            if m.sharpnessVar < 180 { g.sharpness = softAdd(g.sharpness, 6) }
            else if m.sharpnessVar < 280 { g.sharpness = softAdd(g.sharpness, 3) }
            lutId = "era-refresh"
        } else if m.sharpnessVar < 160 {
            g.sharpness = softAdd(g.sharpness, 6)
        }
    }

    private static func clampLook(preference: SceneTonePreference, grade g: inout ColorGradeParams) {
        let maxAbs = preference == .eraRefresh ? 36 : 28
        let brightHi: Int = {
            switch preference {
            case .eraRefresh: return 10
            case .bright: return 22
            default: return maxAbs
            }
        }()
        let shadowHi: Int = {
            switch preference {
            case .eraRefresh: return 8
            case .bright: return 22
            default: return 18
            }
        }()
        let shadowLo = preference == .eraRefresh ? -22 : -16
        let gammaHi: Int = {
            switch preference {
            case .eraRefresh: return 4
            case .bright: return 14
            default: return 18
            }
        }()
        let satHi = preference == .anime ? 32 : maxAbs
        let sharpHi: Int = {
            switch preference {
            case .eraRefresh: return 40
            case .anime: return 28
            default: return 22
            }
        }()
        g.brightness = clampInt(g.brightness, -maxAbs, brightHi)
        g.contrast = clampInt(g.contrast, -maxAbs, maxAbs)
        g.saturation = clampInt(g.saturation, -maxAbs, satHi)
        g.gamma = clampInt(g.gamma, -18, gammaHi)
        g.hue = clampInt(g.hue, -12, 12)
        g.temperature = clampInt(
            g.temperature,
            preference == .eraRefresh ? -30 : -22,
            preference == .warm ? 28 : 22
        )
        g.shadows = clampInt(g.shadows, shadowLo, shadowHi)
        g.highlights = clampInt(g.highlights, -maxAbs, maxAbs)
        g.sharpness = clampInt(g.sharpness, -16, sharpHi)
    }

    private static func softAdd(_ current: Int, _ delta: Int) -> Int { current + delta }
    private static func clamp(_ v: Double, _ lo: Double, _ hi: Double) -> Double {
        min(hi, max(lo, v))
    }
    private static func clampInt(_ v: Int, _ lo: Int, _ hi: Int) -> Int {
        min(hi, max(lo, v))
    }
}
