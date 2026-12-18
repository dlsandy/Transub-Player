import Foundation

/// Build libmpv `vf` chains for color grade / LUT / picture enhance.
/// Mirrors Win `MpvVideoFilters` + light enhance path (unsharp/gradfun).
enum MpvVideoFilters {
    static func buildChain(
        shadows: Int,
        highlights: Int,
        temperature: Int,
        lutPath: String?,
        enhance: Bool
    ) -> String {
        var parts: [String] = []
        let needsRgbGrade = shadows != 0 || highlights != 0 || temperature != 0
        if needsRgbGrade {
            parts.append("format=gbrp")
        }
        if shadows != 0 || highlights != 0 {
            parts.append(buildLevels(shadows: shadows, highlights: highlights))
        }
        if temperature != 0 {
            parts.append(buildTemperature(temperature))
        }
        if let lutPath, !lutPath.isEmpty, FileManager.default.fileExists(atPath: lutPath) {
            parts.append(buildLut3d(lutPath))
        }
        if enhance {
            // Deband then sharpen — same order as Win VideoEnhanceVf (Enhance / General).
            parts.append("gradfun=1.5:16")
            parts.append("unsharp=5:5:1.25:5:5:0.25")
        }
        return parts.joined(separator: ",")
    }

    static func buildLut3d(_ lutPath: String) -> String {
        let normalized = lutPath.replacingOccurrences(of: "\\", with: "/")
        return "lut3d=file=\(quoteFilterPath(normalized)):interp=tetrahedral"
    }

    static func quoteFilterPath(_ path: String) -> String {
        let escaped = path
            .replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: "\"", with: "\\\"")
        return "\"\(escaped)\""
    }

    private static func buildLevels(shadows: Int, highlights: Int) -> String {
        func f(_ v: Double) -> String {
            String(format: "%.4f", v)
        }
        func clamp01(_ v: Double) -> Double { min(1, max(0, v)) }

        var rimin = 0.0, gimin = 0.0, bimin = 0.0
        var rimax = 1.0, gimax = 1.0, bimax = 1.0
        var romin = 0.0, gomin = 0.0, bomin = 0.0
        var romax = 1.0, gomax = 1.0, bomax = 1.0

        if shadows > 0 {
            let t = Double(shadows) / 100.0
            romin = t * 0.32
            gomin = romin
            bomin = romin
            rimax = 1.0 - t * 0.28
            gimax = rimax
            bimax = rimax
        } else if shadows < 0 {
            let crush = abs(Double(shadows)) / 100.0 * 0.28
            rimin = crush
            gimin = crush
            bimin = crush
        }

        if highlights > 0 {
            let t = Double(highlights) / 100.0
            rimax = clamp01(min(rimax, 1.0 - t * 0.26))
            gimax = rimax
            bimax = rimax
        } else if highlights < 0 {
            let t = abs(Double(highlights)) / 100.0
            romax = clamp01(1.0 - t * 0.34)
            gomax = romax
            bomax = romax
        }

        return "colorlevels="
            + "rimin=\(f(rimin)):gimin=\(f(gimin)):bimin=\(f(bimin))"
            + ":rimax=\(f(rimax)):gimax=\(f(gimax)):bimax=\(f(bimax))"
            + ":romin=\(f(romin)):gomin=\(f(gomin)):bomin=\(f(bomin))"
            + ":romax=\(f(romax)):gomax=\(f(gomax)):bomax=\(f(bomax))"
    }

    private static func buildTemperature(_ temperature: Int) -> String {
        func f(_ v: Double) -> String {
            String(format: "%.4f", v)
        }
        let t = Double(ColorGradeParams.clamp(temperature)) / 100.0
        let shadow = t * 0.16
        let mid = t * 0.22
        let high = t * 0.14
        return "colorbalance="
            + "rs=\(f(shadow)):gs=0:bs=\(f(-shadow))"
            + ":rm=\(f(mid)):gm=0:bm=\(f(-mid))"
            + ":rh=\(f(high)):gh=0:bh=\(f(-high))"
    }
}
