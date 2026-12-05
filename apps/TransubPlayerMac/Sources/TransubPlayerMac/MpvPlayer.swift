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

    private let core = LibmpvCore()
    private weak var glView: MpvOpenGLView?
    private var currentSub: String?
    private var lastSeekNotify: Double = -1
    private var started = false
    private var volumeBeforeMute: Int = 80
    private var pollTask: Task<Void, Never>?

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

    func loadFile(_ path: String) async throws {
        if !isRunning {
            try await start()
        }
        mediaPath = path
        paused = false
        position = 0
        duration = 0
        currentSub = nil
        _ = core.command(["loadfile", path, "replace"])
        core.setProperty("pause", bool: false)
        core.setProperty("speed", double: speed)
        core.setProperty("volume", double: Double(muted ? 0 : volume))
        // Seed duration ASAP — observes can lag a tick after replace.
        await seedTimingProperties()
        startPropertyPolling()
    }

    func togglePause() async {
        let next = !paused
        core.setProperty("pause", bool: next)
        paused = next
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

    func setSubtitle(path: String?) async {
        let next = path
        let same = next == currentSub
        if let next, FileManager.default.fileExists(atPath: next) {
            if same {
                _ = core.command(["sub-reload"])
            } else {
                // Drop previous external track so mode switches don't stack sideloaded SRTs.
                _ = core.command(["sub-remove"])
                _ = core.command(["sub-add", next, "select"])
                currentSub = next
            }
            core.setProperty("sub-visibility", string: "yes")
        } else {
            if currentSub != nil {
                _ = core.command(["sub-remove"])
            }
            currentSub = nil
            core.setProperty("sub-visibility", string: "no")
        }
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
        _ = core.command([forward ? "frame-step" : "frame-back-step"])
        paused = true
    }

    func applyPicture(contrast: Double, brightness: Double, saturation: Double, enhance: Bool) async {
        core.setProperty("contrast", double: contrast)
        core.setProperty("brightness", double: brightness)
        core.setProperty("saturation", double: saturation)
        if enhance {
            core.setProperty("sharpen", double: 1.0)
            core.setProperty("deband", string: "yes")
        } else {
            core.setProperty("sharpen", double: 0.0)
            core.setProperty("deband", string: "no")
        }
    }

    func applyLut(_ path: String?) async {
        if let path, FileManager.default.fileExists(atPath: path) {
            core.setProperty("lut", string: path)
        } else {
            core.setProperty("lut", string: "")
        }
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

    func requestThumbnail(at seconds: Double) async -> String? {
        let out = FileManager.default.temporaryDirectory
            .appendingPathComponent("transub-thumb-\(Int(seconds)).jpg").path
        _ = core.command(["screenshot-to-file", out, "video"])
        return FileManager.default.fileExists(atPath: out) ? out : nil
    }

    /// Screenshot current video frame into Application Support/screenshots.
    func takeScreenshot() async -> String? {
        let dir = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/TransubPlayer/screenshots", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let name = "shot-\(Int(Date().timeIntervalSince1970)).jpg"
        let out = dir.appendingPathComponent(name).path
        _ = core.command(["screenshot-to-file", out, "video"])
        guard FileManager.default.fileExists(atPath: out) else { return nil }
        logLine = "Screenshot · \(name)"
        return out
    }

    /// Unload media but keep libmpv/GL alive.
    func stopPlayback() async {
        _ = core.command(["stop"])
        mediaPath = nil
        paused = true
        position = 0
        duration = 0
        currentSub = nil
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
        muted = false
        speed = 1.0
        logLine = "stopped"
    }

    /// Wait briefly until duration is known (or timeout). Used before Engine open.
    func waitForDuration(timeoutMs: Int = 2500) async -> Double {
        if duration > 1 { return duration }
        let steps = max(1, timeoutMs / 50)
        for _ in 0..<steps {
            refreshTimingFromCore()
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
            // Fast poll while duration unknown, then slower keep-alive.
            for _ in 0..<40 {
                guard !Task.isCancelled else { return }
                await MainActor.run { self?.refreshTimingFromCore() }
                if await MainActor.run(body: { self?.duration ?? 0 }) > 1 { break }
                try? await Task.sleep(nanoseconds: 50_000_000)
            }
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 250_000_000)
                await MainActor.run { self?.refreshTimingFromCore() }
            }
        }
    }

    private func seedTimingProperties() async {
        for _ in 0..<20 {
            refreshTimingFromCore()
            if duration > 1 { return }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
    }

    private func refreshTimingFromCore() {
        if let d = core.getDouble("duration"), d.isFinite, d > 0 {
            if abs(d - duration) > 0.05 { duration = d }
        }
        if let t = core.getDouble("time-pos"), t.isFinite, t >= 0 {
            if abs(t - position) >= 0.15 {
                position = t
                if abs(t - lastSeekNotify) >= 0.75 {
                    lastSeekNotify = t
                    onPositionChanged?(t)
                }
            }
        }
        if let p = core.getFlag("pause") {
            if p != paused { paused = p }
        }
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
        case ("eof-reached", .bool(true)):
            onEof?()
        default:
            break
        }
    }
}
