import Foundation

/// In-process libmpv player (macOS). External `mpv --wid` cannot embed across processes
/// and wid support was removed from the modern Cocoa VO — use OpenGL render API instead.
@MainActor
final class MpvPlayer: ObservableObject {
    @Published private(set) var isRunning = false
    @Published private(set) var paused = true
    @Published private(set) var position: Double = 0
    @Published private(set) var duration: Double = 0
    @Published private(set) var mediaPath: String?
    @Published private(set) var logLine: String = ""
    @Published private(set) var glReady = false
    @Published private(set) var muted = false
    @Published private(set) var speed: Double = 1.0
    @Published private(set) var volume: Int = 80
    @Published private(set) var subtitlesVisible = true
    @Published private(set) var subDelay: Double = 0

    private let core = LibmpvCore()
    private weak var glView: MpvOpenGLView?
    private var currentSub: String?
    private var currentSubStamp: SubStamp?
    private var lastSeekNotify: Double = -1
    private var started = false
    private var volumeBeforeMute: Int = 80
    private var pollTask: Task<Void, Never>?
    private var activeLutPath: String?
    private var gradeShadows = 0
    private var gradeHighlights = 0
    private var gradeTemperature = 0
    private var pictureEnhance = false

    /// Win context-menu speed list (no 1.75x).
    static let contextMenuSpeedSteps: [Double] = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0]

    var currentLutPath: String? { activeLutPath }

    /// Display aspect (width/height). Nil until video params settle.
    /// Sync libmpv gets are unsafe on the GL/main thread — callers should prefer observes.
    var videoAspectRatio: Double? {
        nil
    }

    static var screenshotsDirectory: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/TransubPlayer/screenshots", isDirectory: true)
    }

    static var recordingsDirectory: URL {
        SubtitleTrackResolver.defaultDataRoot().appendingPathComponent("recordings", isDirectory: true)
    }

    var onPositionChanged: ((Double) -> Void)?
    var onEof: (() -> Void)?

    static let speedSteps: [Double] = [0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0]

    init() {
        bindCoreCallbacks()
    }

    func attachGLView(_ view: MpvOpenGLView) {
        glView = view
        glReady = true
        if started {
            try? view.attach(core: core)
        }
    }

    func start() async throws {
        if started, isRunning { return }
        await stop()
        bindCoreCallbacks()
        try core.create()
        started = true
        isRunning = true
        if let glView {
            try glView.attach(core: core)
        }
        startPropertyPolling()
        logLine = "libmpv ready"
    }

    /// Load media. When `subtitlePath` is set, attach it atomically via loadfile `sub-file=`
    /// (Win `MpvPlayer.LoadFile` + `--sub-auto=no` parity).
    func loadFile(_ path: String, subtitlePath: String? = nil) async throws {
        if !isRunning {
            try await start()
        }
        mediaPath = path
        position = 0
        duration = 0
        currentSub = nil
        currentSubStamp = nil
        // Pause before replace so loadfile cannot start audio/video under the wait card.
        core.setProperty("pause", bool: true)
        paused = true

        var loadedWithSub = false
        if let sub = subtitlePath, FileManager.default.fileExists(atPath: sub) {
            // mpv: loadfile <url> <flags> <index> <options> — options are comma-separated.
            // Async command queue: loadfile must not block the GL/main thread.
            let err = await core.commandAsync([
                "loadfile", path, "replace", "0", "sub-file=\(Self.escapeMpvOption(sub))",
            ])
            if err >= 0 {
                loadedWithSub = true
                currentSub = sub
                currentSubStamp = SubStamp.make(sub)
                core.setProperty("sub-visibility", bool: true)
            }
        }
        if !loadedWithSub {
            let err = await core.commandAsync(["loadfile", path, "replace"])
            if err < 0 {
                throw MpvError.startFailed("loadfile failed (\(err))")
            }
        }

        await setPaused(true)
        core.setProperty("speed", double: speed)
        core.setProperty("volume", double: Double(muted ? 0 : volume))
        // Seed duration ASAP — observes can lag a tick after replace.
        await seedTimingProperties()
        startPropertyPolling()
    }

    /// Muxed soft-sub tracks (not external sidecars). Win leaves these to mpv; Mac must enable
    /// visibility because `setSubtitle(nil)` previously forced `sub-visibility=no`.
    func hasEmbeddedSoftSubs(timeoutMs: Int = 1500) async -> Bool {
        let deadline = Date().addingTimeInterval(Double(timeoutMs) / 1000.0)
        var sawTracks = false
        while Date() < deadline {
            if await firstEmbeddedSoftSubId() != nil { return true }
            if let count = await core.getIntAsync("track-list/count"), count > 0 {
                sawTracks = true
            }
            try? await Task.sleep(nanoseconds: sawTracks ? 80_000_000 : 50_000_000)
        }
        return await firstEmbeddedSoftSubId() != nil
    }

    /// Select first muxed soft-sub and show it. Returns true if a track was selected.
    @discardableResult
    func selectEmbeddedSoftSubs() async -> Bool {
        guard let sid = await firstEmbeddedSoftSubId() else { return false }
        if currentSub != nil {
            core.setProperty("sub-visibility", bool: true)
            subtitlesVisible = true
            return true
        }
        core.setProperty("sid", string: String(sid))
        core.setProperty("sub-visibility", bool: true)
        subtitlesVisible = true
        logLine = "内置字幕 · track \(sid)"
        return true
    }

    /// Win parity: leave `sid=auto` soft-subs alone — only flip visibility on.
    func revealEmbeddedSoftSubsIfAny() async {
        guard currentSub == nil else { return }
        guard await firstEmbeddedSoftSubId() != nil else { return }
        core.setProperty("sub-visibility", bool: true)
        subtitlesVisible = true
    }

    func setSubtitlesVisible(_ visible: Bool) async {
        subtitlesVisible = visible
        core.setProperty("sub-visibility", bool: visible)
    }

    func toggleSubtitlesVisible() async {
        await setSubtitlesVisible(!subtitlesVisible)
    }

    func adjustSubDelay(_ delta: Double) async {
        let next = max(-60, min(60, subDelay + delta))
        subDelay = next
        core.setProperty("sub-delay", double: next)
    }

    private func firstEmbeddedSoftSubId() async -> Int? {
        guard let count = await core.getIntAsync("track-list/count"), count > 0 else { return nil }
        for i in 0..<count {
            let type = await core.getStringAsync("track-list/\(i)/type") ?? ""
            guard type == "sub" else { continue }
            let external = await core.getFlagAsync("track-list/\(i)/external") ?? false
            if external { continue }
            if let id = await core.getIntAsync("track-list/\(i)/id") {
                return id
            }
        }
        return nil
    }

    func setPaused(_ value: Bool) async {
        core.setProperty("pause", bool: value)
        paused = value
        // Pump one GL frame so any in-flight mpv call that waited on the render
        // thread can complete after pause (otherwise fullscreen pause freezes).
        glView?.needsDisplay = true
        await nudgePresentation()
    }

    func togglePause() async {
        await setPaused(!paused)
    }

    func seek(to seconds: Double) async {
        let t = max(0, seconds)
        core.setProperty("time-pos", double: t)
        position = t
    }

    func seekRelative(_ delta: Double) async {
        let t = max(0, min(duration > 0 ? duration : .greatestFiniteMagnitude, position + delta))
        await seek(to: t)
    }

    func seekToStart() async { await seek(to: 0) }

    func seekToEnd() async {
        guard duration > 1 else { return }
        await seek(to: max(0, duration - 0.5))
    }

    func clearSubtitle() async {
        await setSubtitle(path: nil)
    }

    /// - Parameter reloadIfSame: Windows `SetSubtitle` parity. Growing preview SRT with
    ///   `false` keeps the current track (no `sub-reload`). `true` force-reloads.
    func setSubtitle(path: String?, reloadIfSame: Bool = true) async {
        let next = path
        if let next, FileManager.default.fileExists(atPath: next) {
            let stamp = SubStamp.make(next)
            let samePath = next == currentSub
            if samePath && !reloadIfSame {
                core.setProperty("sub-visibility", bool: true)
                subtitlesVisible = true
                return
            }
            let unchanged = samePath && stamp != nil && stamp == currentSubStamp
            if unchanged {
                core.setProperty("sub-visibility", bool: true)
                subtitlesVisible = true
                return
            }
            if samePath {
                let err = await core.commandAsync(["sub-reload"])
                if err < 0 {
                    _ = await core.commandAsync(["sub-remove"])
                    currentSub = nil
                    currentSubStamp = nil
                    guard await addExternalSubtitle(next) else { return }
                }
            } else {
                _ = await core.commandAsync(["sub-remove"])
                guard await addExternalSubtitle(next) else { return }
            }
            currentSub = next
            currentSubStamp = stamp
            core.setProperty("sub-visibility", bool: true)
            subtitlesVisible = true
            // Avoid publishing logLine on every live reload (SwiftUI invalidation hitch).
            if !samePath {
                logLine = "字幕 · \(URL(fileURLWithPath: next).lastPathComponent)"
            }
        } else if path == nil {
            if currentSub != nil {
                _ = await core.commandAsync(["sub-remove"])
            }
            currentSub = nil
            currentSubStamp = nil
            core.setProperty("sub-visibility", bool: false)
            subtitlesVisible = false
        } else {
            // Path given but missing briefly (atomic SRT replace during generation).
            core.setProperty("sub-visibility", bool: true)
            subtitlesVisible = true
        }
    }

    @discardableResult
    private func addExternalSubtitle(_ path: String) async -> Bool {
        var err = await core.commandAsync(["sub-add", path, "select"])
        if err < 0 {
            // Retry without flags (some libmpv builds are picky about the select flag).
            err = await core.commandAsync(["sub-add", path])
        }
        if err < 0 {
            logLine = "sub-add failed (\(err)): \(URL(fileURLWithPath: path).lastPathComponent)"
            return false
        }
        currentSub = path
        currentSubStamp = SubStamp.make(path)
        return true
    }

    /// mpv loadfile option lists split on commas. Paths like "A,B/file.srt" must be escaped.
    private static func escapeMpvOption(_ value: String) -> String {
        value.replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: ",", with: "\\,")
    }

    func setVolume(_ volume: Int) async {
        let v = max(0, min(130, volume))
        self.volume = v
        if v > 0 { muted = false }
        core.setProperty("volume", double: Double(muted ? 0 : v))
    }

    func adjustVolume(_ delta: Int) async {
        await setVolume(volume + delta)
    }

    func toggleMute() async {
        if muted {
            muted = false
            core.setProperty("volume", double: Double(volumeBeforeMute))
            volume = volumeBeforeMute
        } else {
            volumeBeforeMute = max(volume, 1)
            muted = true
            core.setProperty("volume", double: 0)
        }
    }

    func setSpeed(_ value: Double) async {
        let v = max(0.25, min(3.0, value))
        speed = v
        core.setProperty("speed", double: v)
    }

    func cycleSpeed(forward: Bool = true) async {
        let steps = Self.speedSteps
        let idx = steps.firstIndex(where: { abs($0 - speed) < 0.01 }) ?? 2
        let next: Int
        if forward {
            next = min(steps.count - 1, idx + 1)
        } else {
            next = max(0, idx - 1)
        }
        await setSpeed(steps[next])
    }

    func frameStep(forward: Bool) async {
        _ = await core.commandAsync([forward ? "frame-step" : "frame-back-step"])
        paused = true
    }

    /// Legacy entry — maps to full color grade (brightness/contrast/saturation + enhance).
    func applyPicture(contrast: Double, brightness: Double, saturation: Double, enhance: Bool) async {
        let grade = ColorGradeParams(
            brightness: Int(brightness.rounded()),
            contrast: Int(contrast.rounded()),
            saturation: Int(saturation.rounded())
        )
        await applyColorGrade(grade, enhance: enhance)
    }

    /// Apply equalizer + vf chain (shadows / temperature / LUT / enhance). Win `ApplyColorGrade` parity.
    func applyColorGrade(_ parameters: ColorGradeParams, enhance: Bool? = nil, lutPath: String? = nil) async {
        var grade = parameters
        grade.normalize()
        if let enhance { pictureEnhance = enhance }
        if let lutPath {
            if lutPath.isEmpty {
                activeLutPath = nil
            } else if FileManager.default.fileExists(atPath: lutPath) {
                activeLutPath = lutPath
            }
        }

        core.setProperty("brightness", double: Double(grade.brightness))
        core.setProperty("contrast", double: Double(grade.contrast))
        core.setProperty("saturation", double: Double(grade.saturation))
        core.setProperty("gamma", double: Double(grade.gamma))
        core.setProperty("hue", double: Double(grade.hue))

        // Grade sharpness via mpv property; enhance adds vf unsharp/gradfun separately.
        let sharpen = ColorGradeParams.toMpvSharpen(grade.sharpness)
        core.setProperty("sharpen", double: sharpen)
        if !pictureEnhance {
            core.setProperty("deband", string: "no")
        }

        gradeShadows = grade.shadows
        gradeHighlights = grade.highlights
        gradeTemperature = grade.temperature
        await rebuildVideoFilters()
    }

    func applyLut(_ path: String?) async {
        if let path, FileManager.default.fileExists(atPath: path) {
            activeLutPath = path
        } else {
            activeLutPath = nil
        }
        await rebuildVideoFilters()
    }

    /// Neutral grade for hold-Y compare (keep enhance/LUT off for true source look).
    func applyNeutralCompare() async {
        core.setProperty("brightness", double: 0)
        core.setProperty("contrast", double: 0)
        core.setProperty("saturation", double: 0)
        core.setProperty("gamma", double: 0)
        core.setProperty("hue", double: 0)
        core.setProperty("sharpen", double: 0)
        core.setProperty("deband", string: "no")
        _ = await core.commandAsync(["vf", "clr"])
        core.setProperty("vf", string: "")
    }

    private func rebuildVideoFilters() async {
        let chain = MpvVideoFilters.buildChain(
            shadows: gradeShadows,
            highlights: gradeHighlights,
            temperature: gradeTemperature,
            lutPath: activeLutPath,
            enhance: pictureEnhance
        )
        if chain.isEmpty {
            _ = await core.commandAsync(["vf", "clr"])
            core.setProperty("vf", string: "")
            return
        }
        core.setProperty("vf", string: chain)
    }

    func startRecording(to output: String) async {
        core.setProperty("stream-record", string: output)
        logLine = "Recording · \(output)"
    }

    func stopRecording() async {
        core.setProperty("stream-record", string: "")
        logLine = "Recording stopped"
    }

    func nudgePresentation() async {
        glView?.needsDisplay = true
    }

    /// Freeze OpenGL redraw (fullscreen transition / quit). Safe if GL not ready.
    func suspendRendering() {
        glView?.suspendRendering()
    }

    func resumeRendering() {
        glView?.resumeRendering()
    }

    /// Prepare for window `setFrame`: hide GL, keep VO fed via SKIP_RENDERING + report_swap.
    /// Do **not** stop the render pump — a stopped pump left VO in `flip_page` and froze UI.
    func beginWindowGeometryTransition() {
        guard let glView else { return }
        glView.suspendRendering()
        glView.isHidden = true
        glView.feedRenderGate()
        if started, glView.renderPumpRunning == false {
            glView.startRenderPump()
        }
    }

    /// Resume GL after AppKit has finished the frame change (called on a deferred main turn).
    func endWindowGeometryTransition() {
        guard let glView else { return }
        glView.isHidden = false
        glView.resumeRendering()
        if started {
            glView.startRenderPump()
        }
        glView.feedRenderGate()
        glView.needsDisplay = true
        // Defer context update — never call update() in the same turn as setFrame.
        DispatchQueue.main.async { [weak glView] in
            guard let glView, !PlayerFullscreen.isGeometryTransitioning else { return }
            glView.openGLContext?.update()
            glView.needsDisplay = true
        }
    }

    /// Legacy alias.
    func noteWindowGeometryChanged() {
        endWindowGeometryTransition()
    }

    func detachRenderForFullscreenTransition() {
        beginWindowGeometryTransition()
    }

    func reattachRenderAfterFullscreenTransition() {
        endWindowGeometryTransition()
    }

    /// Current-frame snapshot only (`seconds` reserved for a future off-main seek probe).
    func requestThumbnail(at seconds: Double) async -> String? {
        _ = seconds
        let out = FileManager.default.temporaryDirectory
            .appendingPathComponent("transub-thumb-\(Int(Date().timeIntervalSince1970)).jpg").path
        guard await screenshotToFile(out) else { return nil }
        return out
    }

    /// Screenshot current video frame into `directory` (default Application Support/screenshots).
    func takeScreenshot(directory: URL? = nil) async -> String? {
        let dir = directory ?? Self.screenshotsDirectory
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let name = "shot-\(Int(Date().timeIntervalSince1970)).jpg"
        let out = dir.appendingPathComponent(name).path
        guard await screenshotToFile(out) else { return nil }
        logLine = "Screenshot · \(name)"
        return out
    }

    func applyPlaybackDefaults(hwDec: String, videoFit: String, speed: Double) async {
        let hw = hwDec.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        core.setProperty("hwdec", string: hw.isEmpty ? "auto" : hw)
        switch videoFit {
        case "cover":
            core.setProperty("keepaspect", bool: true)
            core.setProperty("panscan", double: 1.0)
        case "stretch":
            core.setProperty("keepaspect", bool: false)
            core.setProperty("panscan", double: 0)
        default:
            core.setProperty("keepaspect", bool: true)
            core.setProperty("panscan", double: 0)
        }
        await setSpeed(speed)
    }

    func applySubtitleAppearance(
        font: String,
        size: Double,
        border: Double,
        marginY: Double,
        bold: Bool,
        delay: Double,
        visible: Bool
    ) async {
        let fontName = font.trimmingCharacters(in: .whitespacesAndNewlines)
        core.setProperty("sub-font", string: fontName.isEmpty ? "PingFang SC" : fontName)
        core.setProperty("sub-font-size", string: String(Int(size.rounded())))
        core.setProperty("sub-border-size", string: String(format: "%.1f", border))
        core.setProperty("sub-margin-y", string: String(Int(marginY.rounded())))
        core.setProperty("sub-bold", string: bold ? "yes" : "no")
        subDelay = delay
        core.setProperty("sub-delay", double: delay)
        await setSubtitlesVisible(visible)
    }

    /// Write current video frame to `path` (used by scene-tone live capture).
    func screenshotToFile(_ path: String) async -> Bool {
        // Must leave MainActor free — screenshot waits on a rendered frame.
        _ = await core.commandAsync(["screenshot-to-file", path, "video"])
        if !FileManager.default.fileExists(atPath: path) {
            try? await Task.sleep(nanoseconds: 150_000_000)
        }
        return FileManager.default.fileExists(atPath: path)
    }

    /// Unload media but keep libmpv/GL alive.
    func stopPlayback() async {
        _ = await core.commandAsync(["stop"])
        mediaPath = nil
        paused = true
        position = 0
        duration = 0
        currentSub = nil
        currentSubStamp = nil
        logLine = "Stopped"
    }

    func stop() async {
        pollTask?.cancel()
        pollTask = nil
        glView?.destroyRender()
        core.destroy()
        started = false
        isRunning = false
        paused = true
        position = 0
        duration = 0
        mediaPath = nil
        currentSub = nil
        currentSubStamp = nil
        muted = false
        speed = 1.0
        logLine = "stopped"
    }

    /// Wait briefly until duration is known (or timeout). Used before Engine open.
    func waitForDuration(timeoutMs: Int = 2500) async -> Double {
        if duration > 1 { return duration }
        let steps = max(1, timeoutMs / 50)
        for _ in 0..<steps {
            await refreshTimingFromCoreAsync()
            if duration > 1 { return duration }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
        return duration
    }

    private func bindCoreCallbacks() {
        core.onProperty = { [weak self] name, value in
            Task { @MainActor in self?.handleProperty(name, value) }
        }
        core.onEof = { [weak self] in
            Task { @MainActor in self?.onEof?() }
        }
    }

    private func startPropertyPolling() {
        pollTask?.cancel()
        pollTask = Task { [weak self] in
            // Bootstrap only — steady playback uses property observes.
            // Never sync-get on the GL/main thread (advanced-control deadlock).
            for _ in 0..<40 {
                guard !Task.isCancelled else { return }
                await self?.refreshTimingFromCoreAsync()
                if await MainActor.run(body: { self?.duration ?? 0 }) > 1 { break }
                try? await Task.sleep(nanoseconds: 50_000_000)
            }
            // No 1 Hz sync poll during playback — that raced sub-reload and froze the UI.
        }
    }

    private func seedTimingProperties() async {
        for _ in 0..<20 {
            await refreshTimingFromCoreAsync()
            if duration > 1 { return }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
    }

    private func refreshTimingFromCoreAsync() async {
        let d = await core.getDoubleAsync("duration")
        let t = await core.getDoubleAsync("time-pos")
        let p = await core.getFlagAsync("pause")
        if let d, d.isFinite, d > 0, abs(d - duration) > 0.05 { duration = d }
        if let t, t.isFinite, t >= 0, abs(t - position) >= 0.15 {
            position = t
            if abs(t - lastSeekNotify) >= 0.75 {
                lastSeekNotify = t
                onPositionChanged?(t)
            }
        }
        if let p, p != paused { paused = p }
    }

    private func handleProperty(_ name: String, _ value: LibmpvCore.LibmpvValue) {
        switch (name, value) {
        case ("time-pos", .double(let v)):
            guard v.isFinite, v >= 0 else { return }
            if abs(v - position) >= 0.15 { position = v }
            if abs(v - lastSeekNotify) >= 0.75 {
                lastSeekNotify = v
                onPositionChanged?(v)
            }
        case ("duration", .double(let v)):
            guard v.isFinite, v > 0 else { return }
            duration = v
        case ("pause", .bool(let b)):
            paused = b
        default:
            break
        }
    }
}

private struct SubStamp: Equatable {
    var mtime: Date?
    var size: UInt64

    static func make(_ path: String) -> SubStamp? {
        guard let attrs = try? FileManager.default.attributesOfItem(atPath: path) else { return nil }
        return SubStamp(
            mtime: attrs[.modificationDate] as? Date,
            size: (attrs[.size] as? NSNumber)?.uint64Value ?? 0
        )
    }
}
