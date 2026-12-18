import AppKit
import Foundation

/// Sample a few downscaled frames via ffmpeg and aggregate `SceneToneMetrics`.
/// All Process / pixel work runs off the main actor so open/follow never freezes SwiftUI.
enum SceneToneSampler {
    private static let frameWidth = 128
    private static let sampleCount = 4
    private static let maxConsecutiveGrabFails = 2

    static func sample(
        mediaPath: String,
        durationHintSec: Double = 0
    ) async -> SceneToneMetrics? {
        guard !mediaPath.isEmpty,
              !isNonLocal(mediaPath),
              FileManager.default.fileExists(atPath: mediaPath)
        else { return nil }

        return await Task.detached(priority: .utility) {
            await sampleOffMain(mediaPath: mediaPath, durationHintSec: durationHintSec)
        }.value
    }

    /// Analyze a still image (jpg/png) from ffmpeg or mpv screenshot.
    static func analyzeImageFile(_ path: String) -> SceneToneMetrics? {
        analyzeImageFileSync(path)
    }

    /// Off-main entry for live screenshots captured on the player thread.
    static func analyzeImageFileAsync(_ path: String) async -> SceneToneMetrics? {
        await Task.detached(priority: .utility) {
            analyzeImageFileSync(path)
        }.value
    }

    // MARK: - Off-main pipeline

    private static func sampleOffMain(
        mediaPath: String,
        durationHintSec: Double
    ) async -> SceneToneMetrics? {
        guard let ffmpeg = findFfmpeg() else { return nil }

        var duration = durationHintSec > 1 ? durationHintSec : 0
        if duration <= 1 {
            duration = probeDuration(ffmpeg: ffmpeg, mediaPath: mediaPath)
        }
        let knownDuration = duration > 1
        let times = buildSampleTimes(duration: duration, knownDuration: knownDuration)

        let tempDir = SubtitleTrackResolver.defaultDataRoot()
            .appendingPathComponent("cache/scene-tone", isDirectory: true)
        try? FileManager.default.createDirectory(at: tempDir, withIntermediateDirectories: true)

        var accumulated: [SceneToneMetrics] = []
        var consecutiveFails = 0

        for (i, t) in times.enumerated() {
            if Task.isCancelled { break }
            let outFile = tempDir
                .appendingPathComponent("st-\(ProcessInfo.processInfo.processIdentifier)-\(i)-\(UUID().uuidString).jpg")
                .path
            defer { try? FileManager.default.removeItem(atPath: outFile) }

            let ok = grabFrame(ffmpeg: ffmpeg, mediaPath: mediaPath, seconds: t, outFile: outFile)
            if !ok || !FileManager.default.fileExists(atPath: outFile) {
                consecutiveFails += 1
                if !knownDuration && consecutiveFails >= maxConsecutiveGrabFails { break }
                continue
            }
            consecutiveFails = 0
            if let metrics = analyzeImageFileSync(outFile) {
                accumulated.append(metrics)
            }
        }

        return accumulated.isEmpty ? nil : average(accumulated)
    }

    private static func analyzeImageFileSync(_ path: String) -> SceneToneMetrics? {
        guard let image = NSImage(contentsOfFile: path),
              let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil)
        else { return nil }

        var w = cg.width
        var h = cg.height
        guard w >= 8, h >= 8 else { return nil }

        let analyzeMax = 256
        let source: CGImage
        if w > analyzeMax || h > analyzeMax {
            let scale = min(Double(analyzeMax) / Double(w), Double(analyzeMax) / Double(h))
            let tw = max(8, Int((Double(w) * scale).rounded()))
            let th = max(8, Int((Double(h) * scale).rounded()))
            guard let ctx = CGContext(
                data: nil,
                width: tw,
                height: th,
                bitsPerComponent: 8,
                bytesPerRow: tw * 4,
                space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
            ) else { return nil }
            ctx.interpolationQuality = .medium
            ctx.draw(cg, in: CGRect(x: 0, y: 0, width: tw, height: th))
            guard let scaled = ctx.makeImage() else { return nil }
            source = scaled
            w = tw
            h = th
        } else {
            source = cg
        }

        guard let data = source.dataProvider?.data,
              let ptr = CFDataGetBytePtr(data)
        else { return nil }

        let bpp = max(1, source.bitsPerPixel / 8)
        let bytesPerRow = source.bytesPerRow
        let step = 2
        let capacity = ((w + step - 1) / step) * ((h + step - 1) / step)
        var L = [Float](repeating: 0, count: capacity)
        var count = 0
        var sumL = 0.0, sumWarm = 0.0, sumChroma = 0.0
        var neutralWarm = 0.0
        var neutralCount = 0
        var shadowClip = 0
        var highlightClip = 0

        for y in Swift.stride(from: 0, to: h, by: step) {
            let row = y * bytesPerRow
            for x in Swift.stride(from: 0, to: w, by: step) {
                let o = row + x * bpp
                guard o + 2 < CFDataGetLength(data) else { continue }
                let r: Double
                let g: Double
                let b: Double
                if source.alphaInfo == .premultipliedFirst || source.bitmapInfo.contains(.byteOrder32Little) {
                    b = Double(ptr[o]) / 255.0
                    g = Double(ptr[o + 1]) / 255.0
                    r = Double(ptr[o + 2]) / 255.0
                } else {
                    r = Double(ptr[o]) / 255.0
                    g = Double(ptr[o + 1]) / 255.0
                    b = Double(ptr[o + 2]) / 255.0
                }
                let lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) * 100.0
                L[count] = Float(lum)
                count += 1
                sumL += lum
                if lum < 5 { shadowClip += 1 }
                if lum > 95 { highlightClip += 1 }

                let warm = (r - b) * 50.0
                let tint = (g - (r + b) * 0.5) * 50.0
                let chroma = (warm * warm + tint * tint).squareRoot()
                sumWarm += warm
                sumChroma += chroma
                if chroma < 12 && lum > 15 && lum < 88 {
                    neutralWarm += warm
                    neutralCount += 1
                }
            }
        }

        guard count >= 16 else { return nil }

        let meanL = sumL / Double(count)
        var varSum = 0.0
        for i in 0..<count {
            let d = Double(L[i]) - meanL
            varSum += d * d
        }
        let stdL = (varSum / Double(count)).squareRoot()
        let castWarm = neutralCount > count / 100
            ? neutralWarm / Double(neutralCount)
            : sumWarm / Double(count) * 0.25

        let gw = (w + step - 1) / step
        let gh = (h + step - 1) / step
        var lapAcc = 0.0
        var lapCount = 0
        if gw > 2 && gh > 2 {
            for gy in 1..<(gh - 1) {
                for gx in 1..<(gw - 1) {
                    let idx = gy * gw + gx
                    guard idx < count else { continue }
                    let c = Double(L[idx])
                    let up = Double(L[(gy - 1) * gw + gx])
                    let dn = Double(L[(gy + 1) * gw + gx])
                    let lf = Double(L[gy * gw + (gx - 1)])
                    let rt = Double(L[gy * gw + (gx + 1)])
                    let lap = up + dn + lf + rt - 4 * c
                    lapAcc += lap * lap
                    lapCount += 1
                }
            }
        }

        let sorted = L[0..<count].sorted()
        let medianL = Double(sorted[count / 2])
        let p5 = Double(sorted[min(count - 1, max(0, Int(Double(count) * 0.05)))])
        let p95 = Double(sorted[min(count - 1, max(0, Int(Double(count) * 0.95)))])

        return SceneToneMetrics(
            meanL: meanL,
            medianL: medianL,
            stdL: stdL,
            p5L: p5,
            p95L: p95,
            shadowClip: Double(shadowClip) / Double(count),
            highlightClip: Double(highlightClip) / Double(count),
            meanChroma: sumChroma / Double(count),
            warmthCast: castWarm,
            sharpnessVar: lapCount > 0 ? lapAcc / Double(lapCount) : 300
        )
    }

    // MARK: - Helpers

    private static func isNonLocal(_ path: String) -> Bool {
        let lower = path.lowercased()
        if lower.hasPrefix("http://") || lower.hasPrefix("https://") || lower.hasPrefix("rtmp") {
            return true
        }
        if lower.hasPrefix("udp://") || lower.hasPrefix("srt://") || lower.hasPrefix("avs://") {
            return true
        }
        return false
    }

    private static var cachedFfmpeg: String?

    private static func findFfmpeg() -> String? {
        if let cachedFfmpeg { return cachedFfmpeg }
        let candidates = [
            "/opt/homebrew/bin/ffmpeg",
            "/usr/local/bin/ffmpeg",
            "/opt/local/bin/ffmpeg",
        ]
        for c in candidates where FileManager.default.isExecutableFile(atPath: c) {
            cachedFfmpeg = c
            return c
        }
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/which")
        proc.arguments = ["ffmpeg"]
        let pipe = Pipe()
        proc.standardOutput = pipe
        proc.standardError = FileHandle.nullDevice
        do {
            try proc.run()
            proc.waitUntilExit()
            let data = pipe.fileHandleForReading.readDataToEndOfFile()
            let path = String(data: data, encoding: .utf8)?
                .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            if !path.isEmpty, FileManager.default.isExecutableFile(atPath: path) {
                cachedFfmpeg = path
                return path
            }
        } catch { /* ignore */ }
        return nil
    }

    private static func buildSampleTimes(duration: Double, knownDuration: Bool) -> [Double] {
        if !knownDuration {
            return [1.0, 3.0, 8.0, 15.0]
        }
        let margin = max(0.4, duration * 0.08)
        let span = max(0.4, duration - margin * 2)
        return (0..<sampleCount).map { i in
            margin + span * ((Double(i) + 0.5) / Double(sampleCount))
        }
    }

    private static func probeDuration(ffmpeg: String, mediaPath: String) -> Double {
        let dir = URL(fileURLWithPath: ffmpeg).deletingLastPathComponent()
        let ffprobe = dir.appendingPathComponent("ffprobe").path
        guard FileManager.default.isExecutableFile(atPath: ffprobe) else { return 0 }

        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: ffprobe)
        proc.arguments = [
            "-v", "error",
            "-show_entries", "format=duration",
            "-of", "default=noprint_wrappers=1:nokey=1",
            mediaPath,
        ]
        let out = Pipe()
        proc.standardOutput = out
        proc.standardError = FileHandle.nullDevice
        do {
            try proc.run()
            proc.waitUntilExit()
            let text = String(data: out.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8)?
                .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            return Double(text) ?? 0
        } catch {
            return 0
        }
    }

    private static func grabFrame(
        ffmpeg: String,
        mediaPath: String,
        seconds: Double,
        outFile: String
    ) -> Bool {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: ffmpeg)
        proc.arguments = [
            "-hide_banner", "-loglevel", "error",
            "-ss", String(format: "%.3f", seconds),
            "-i", mediaPath,
            "-frames:v", "1",
            "-vf", "scale=\(frameWidth):-2",
            "-q:v", "8",
            "-y", outFile,
        ]
        // Unread stderr Pipe can fill and deadlock waitUntilExit.
        proc.standardOutput = FileHandle.nullDevice
        proc.standardError = FileHandle.nullDevice
        do {
            try proc.run()
            proc.waitUntilExit()
            return proc.terminationStatus == 0 && FileManager.default.fileExists(atPath: outFile)
        } catch {
            return false
        }
    }

    private static func average(_ list: [SceneToneMetrics]) -> SceneToneMetrics {
        func mean(_ sel: (SceneToneMetrics) -> Double) -> Double {
            list.map(sel).reduce(0, +) / Double(list.count)
        }
        return SceneToneMetrics(
            meanL: mean(\.meanL),
            medianL: mean(\.medianL),
            stdL: mean(\.stdL),
            p5L: mean(\.p5L),
            p95L: mean(\.p95L),
            shadowClip: mean(\.shadowClip),
            highlightClip: mean(\.highlightClip),
            meanChroma: mean(\.meanChroma),
            warmthCast: mean(\.warmthCast),
            sharpnessVar: mean(\.sharpnessVar)
        )
    }
}
