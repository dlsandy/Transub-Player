import Foundation

/// Scene tone: grade from current picture, optionally follow playback when look changes.
@MainActor
final class SceneToneController {
    private let seekJumpSec = 7.0
    private let minResampleIntervalSec = 10.0
    private let followDebounceMs: UInt64 = 380_000_000
    private let openCaptureDelayMs: UInt64 = 450_000_000

    private var sessionTask: Task<Void, Never>?
    private var followTask: Task<Void, Never>?
    private var lastKey: String?
    private var mediaPath: String?
    private var mediaGen = 0
    private var runId = 0
    private var followArmed = false
    private var openInFlight = false
    private var followSeq = 0

    private var lastMetrics: SceneToneMetrics?
    private var lastGrade: ColorGradeParams?
    private var lastLutId: String?
    private var lastSamplePos = -1.0
    private var lastSampleUtc = Date.distantPast
    private var phase: SceneToneUiPhase = .off
    private var sceneTag: String?

    private var isEnabled: () -> Bool = { false }
    private var preference: () -> SceneTonePreference = { .natural }
    private var intensity: () -> SceneToneIntensity = { .medium }
    private var followEnabled: () -> Bool = { false }
    private var followPaused: () -> Bool = { false }
    private var isAlive: () -> Bool = { true }
    private var getPosition: () -> Double = { 0 }
    private var isPaused: () -> Bool = { true }
    private var isSeekQuiet: () -> Bool = { false }
    private var tryCaptureFrame: (String) async -> Bool = { _ in false }
    private var onApply: (ColorGradeParams, String?, SceneTonePreference, Bool, Int) -> Void = { _, _, _, _, _ in }
    private var onStatus: (SceneToneUiState) -> Void = { _ in }
    private var onLog: (String) -> Void = { _ in }

    func configure(
        isEnabled: @escaping () -> Bool,
        preference: @escaping () -> SceneTonePreference,
        intensity: @escaping () -> SceneToneIntensity,
        followEnabled: @escaping () -> Bool,
        followPaused: @escaping () -> Bool,
        isAlive: @escaping () -> Bool,
        getPosition: @escaping () -> Double,
        isPaused: @escaping () -> Bool,
        isSeekQuiet: @escaping () -> Bool,
        tryCaptureFrame: @escaping (String) async -> Bool,
        onApply: @escaping (ColorGradeParams, String?, SceneTonePreference, Bool, Int) -> Void,
        onStatus: @escaping (SceneToneUiState) -> Void,
        onLog: @escaping (String) -> Void
    ) {
        self.isEnabled = isEnabled
        self.preference = preference
        self.intensity = intensity
        self.followEnabled = followEnabled
        self.followPaused = followPaused
        self.isAlive = isAlive
        self.getPosition = getPosition
        self.isPaused = isPaused
        self.isSeekQuiet = isSeekQuiet
        self.tryCaptureFrame = tryCaptureFrame
        self.onApply = onApply
        self.onStatus = onStatus
        self.onLog = onLog
    }

    func request(mediaPath: String?, mediaGeneration: Int, durationHintSec: Double = 0) {
        guard isEnabled() else { return }
        let pref = preference()
        let inten = intensity()
        let key = "\(mediaPath ?? "")|\(pref.rawValue)|\(inten.rawValue)|\(mediaGeneration)"
        if lastKey == key { return }

        cancelSession(keepPhase: false)
        lastKey = key
        self.mediaPath = mediaPath
        mediaGen = mediaGeneration
        followArmed = false
        openInFlight = true
        lastMetrics = nil
        lastGrade = nil
        lastLutId = nil
        lastSamplePos = -1
        lastSampleUtc = Date()
        runId += 1
        let rid = runId
        phase = .analyzing
        sceneTag = nil
        publishStatus()

        sessionTask = Task { [weak self] in
            await self?.runOpen(
                mediaPath: mediaPath,
                preference: pref,
                mediaGeneration: mediaGeneration,
                runId: rid,
                durationHintSec: durationHintSec
            )
        }
    }

    func requestNow(mediaPath: String?, mediaGeneration: Int, durationHintSec: Double = 0) {
        lastKey = nil
        request(mediaPath: mediaPath, mediaGeneration: mediaGeneration, durationHintSec: durationHintSec)
    }

    func onPlaybackClock(position: Double, paused: Bool, mediaGeneration: Int) {
        guard !paused, isEnabled(), followEnabled(), !followPaused(), !isSeekQuiet() else { return }
        guard followArmed, !openInFlight, mediaGeneration == mediaGen else { return }

        let now = Date()
        let seekJump = lastSamplePos >= 0 && abs(position - lastSamplePos) >= seekJumpSec
        let intervalDue = now.timeIntervalSince(lastSampleUtc) >= minResampleIntervalSec
            && (lastSamplePos < 0 || abs(position - lastSamplePos) >= 2.5)
        guard seekJump || intervalDue else { return }

        if followTask != nil, !seekJump { return }
        followTask?.cancel()
        followSeq &+= 1
        let seq = followSeq
        let rid = runId
        followTask = Task { [weak self] in
            await self?.runFollow(position: position, mediaGeneration: mediaGeneration, runId: rid, followSeq: seq)
        }
    }

    func abortInFlight() {
        cancelSession(keepPhase: true)
        runId += 1
        openInFlight = false
        followArmed = false
        if phase == .analyzing || phase == .following {
            phase = .paused
        }
        publishStatus()
    }

    func cancel() {
        cancelSession(keepPhase: false)
        lastKey = nil
        followArmed = false
        openInFlight = false
        runId += 1
        phase = .off
        sceneTag = nil
        publishStatus()
    }

    func notifyUiRefresh() {
        publishStatus()
    }

    // MARK: - Private

    private func cancelSession(keepPhase: Bool) {
        followTask?.cancel()
        followTask = nil
        sessionTask?.cancel()
        sessionTask = nil
        if !keepPhase { /* phase set by caller */ }
    }

    private func runOpen(
        mediaPath: String?,
        preference pref: SceneTonePreference,
        mediaGeneration: Int,
        runId: Int,
        durationHintSec: Double
    ) async {
        defer {
            if runId == self.runId {
                openInFlight = false
                if isEnabled(), followEnabled() {
                    followArmed = true
                }
            }
        }

        do {
            try await Task.sleep(nanoseconds: openCaptureDelayMs)
        } catch { return }

        let metrics = await captureMetrics(
            mediaPath: mediaPath,
            durationHintSec: durationHintSec,
            preferLive: true
        )

        guard isRunCurrent(runId), isAlive(), isEnabled() else { return }
        applyMapped(
            preference: preference(),
            metrics: metrics,
            announce: true,
            position: safePosition(),
            runId: runId,
            mediaGeneration: mediaGeneration,
            following: false
        )
    }

    private func runFollow(position: Double, mediaGeneration: Int, runId: Int, followSeq: Int) async {
        defer {
            // Only clear if we are still the active follow generation.
            if self.followSeq == followSeq { followTask = nil }
        }
        do {
            try await Task.sleep(nanoseconds: followDebounceMs)
        } catch { return }

        guard self.followSeq == followSeq else { return }
        guard isRunCurrent(runId), isAlive(), isEnabled() else { return }
        guard !isPaused(), followEnabled(), !followPaused(), !isSeekQuiet() else { return }
        guard followArmed, mediaGeneration == mediaGen else { return }

        let path = mediaPath
        // Follow must look at the current picture, not the same four open-time sample stamps.
        let metrics = await captureMetrics(mediaPath: path, durationHintSec: 0, preferLive: true)
        if Task.isCancelled { return }
        guard let metrics else {
            lastSamplePos = position
            lastSampleUtc = Date()
            return
        }
        guard isRunCurrent(runId), isEnabled() else { return }
        if !SceneToneMapper.metricsChangedEnough(previous: lastMetrics, next: metrics) {
            lastSamplePos = position
            lastSampleUtc = Date()
            return
        }
        applyMapped(
            preference: preference(),
            metrics: metrics,
            announce: false,
            position: position,
            runId: runId,
            mediaGeneration: mediaGeneration,
            following: true
        )
    }

    private func captureMetrics(
        mediaPath: String?,
        durationHintSec: Double,
        preferLive: Bool
    ) async -> SceneToneMetrics? {
        if let mediaPath,
           !mediaPath.isEmpty,
           FileManager.default.fileExists(atPath: mediaPath)
        {
            if let fromFile = await SceneToneSampler.sample(
                mediaPath: mediaPath,
                durationHintSec: durationHintSec
            ) {
                return fromFile
            }
        }

        guard preferLive, !Task.isCancelled, !isSeekQuiet() else { return nil }

        let dir = SubtitleTrackResolver.defaultDataRoot()
            .appendingPathComponent("cache/scene-tone", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let livePath = dir.appendingPathComponent("live-\(ProcessInfo.processInfo.processIdentifier).jpg").path
        defer { try? FileManager.default.removeItem(atPath: livePath) }
        if await tryCaptureFrame(livePath) {
            // Pixel stats off MainActor — NSImage decode + histogram must not hitch playback.
            return await SceneToneSampler.analyzeImageFileAsync(livePath)
        }
        return nil
    }

    private func applyMapped(
        preference: SceneTonePreference,
        metrics: SceneToneMetrics?,
        announce: Bool,
        position: Double,
        runId: Int,
        mediaGeneration: Int,
        following: Bool
    ) {
        guard isRunCurrent(runId), isEnabled(), isAlive(), !followPaused() else { return }

        let mapped = SceneToneMapper.map(preference: preference, metrics: metrics, intensity: intensity())
        let lutChanged = (lastLutId ?? "") != (mapped.lutId ?? "")
        if !announce, !lutChanged, !SceneToneMapper.gradeChangedEnough(previous: lastGrade, next: mapped.grade) {
            lastMetrics = metrics ?? lastMetrics
            lastSamplePos = position
            lastSampleUtc = Date()
            return
        }

        let lutPath = LutPresets.path(forId: mapped.lutId)
        if let metrics {
            let tag = SceneToneMapper.describeScene(metrics)
            onLog(following
                  ? "场景影调 · 随景 · \(tag) · L=\(String(format: "%.1f", metrics.medianL))"
                  : "场景影调 · \(tag) · \(preference.rawValue) · L=\(String(format: "%.1f", metrics.medianL))")
            phase = following ? .following : .active
            sceneTag = tag
        } else {
            onLog("场景影调 · 基线 · \(preference.rawValue)")
            phase = .baselineOnly
            sceneTag = nil
        }

        guard isRunCurrent(runId), isEnabled(), !followPaused() else { return }
        onApply(mapped.grade, lutPath, preference, announce, mediaGeneration)
        publishStatus()

        guard runId == self.runId else { return }
        lastMetrics = metrics
        lastGrade = mapped.grade
        lastLutId = mapped.lutId
        lastSamplePos = position
        lastSampleUtc = Date()
    }

    private func publishStatus() {
        let currentPhase: SceneToneUiPhase = {
            if !isEnabled() { return .off }
            if followPaused() { return .paused }
            return phase
        }()
        onStatus(SceneToneUiState(
            phase: currentPhase,
            sceneTag: sceneTag,
            preference: preference(),
            intensity: intensity(),
            followEnabled: followEnabled(),
            followPaused: followPaused()
        ))
    }

    private func isRunCurrent(_ rid: Int) -> Bool { rid == runId }

    private func safePosition() -> Double {
        getPosition()
    }
}
