import AppKit
import Combine
import Foundation
import SafeWindowGeometry

/// Orchestrates in-process libmpv playback + Engine sidecar + playlist/LAN/picture extras.
@MainActor
final class PlayerSession: ObservableObject {
    let engine = EngineClient()
    let mpv = MpvPlayer()
    let playlist = PlaylistStore()
    let favorites = FavoritesStore()
    let recent = RecentFilesStore()
    let lan = LanShareServer()

    @Published var settings = MacPlayerSettings.load()
    @Published var subtitleMode: SubtitleDisplayMode = .zh
    @Published var statusText = "Open a video to start · Apple Silicon"
    @Published private(set) var chromeVisible = true
    @Published var isRecording = false
    @Published var showSettings = false
    @Published var showPlaylist = false
    @Published var showOpenUrl = false
    @Published var showSetupWizard = false
    @Published var showOnlineSubtitlePicker = false
    @Published var onlinePickerMediaPath: String?
    @Published var openUrlText = ""
    @Published var isFullscreen = false
    /// Windows Opening / WaitZh overlay phase.
    @Published var subtitleWaitPhase: SubtitleWaitPhase = .idle
    /// True while we hold playback for bootstrap / wait-for-zh (Space skips).
    @Published var isHoldingForSubtitles = false
    /// Scene tone UI strip (Win ColorGrade panel status).
    @Published private(set) var sceneToneUi = SceneToneUiState(
        phase: .off,
        sceneTag: nil,
        preference: .natural,
        intensity: .medium,
        followEnabled: true,
        followPaused: false
    )
    /// Hold Y / 对比 — show ungraded picture.
    @Published private(set) var sceneToneComparing = false
    /// Cached same-folder sidecars (refreshed on open / sidecar change — not per-frame).
    @Published private(set) var cachedLocalSidecars: [SidecarSubtitleDiscovery.Sidecar] = []

    var subPaths = SubtitleTrackResolver.Paths()
    private var hideChromeTask: Task<Void, Never>?
    private var recordPath: String?
    private var subtitlePollTask: Task<Void, Never>?
    private var positionPersistTask: Task<Void, Never>?
    var openInFlight = false
    var openGeneration = 0
    private var subtitleReloadTask: Task<Void, Never>?
    private let subtitleGate = PreviewSubtitleGate()
    private var cancellables = Set<AnyCancellable>()
    private var autoModelDownloadStarted = false
    private var autoMtDownloadStarted = false
    private var waitTargetSeconds: Double = 0
    /// After skip / auto-release, ignore Engine progress that would re-open the wait card.
    var subtitleWaitReleased = false
    /// Arm ASR restart only after need_model/download/degraded — not on every mt_ready.
    private var mtAsrRestartArmed = false
    private var mtRestartInFlight = false
    /// Consume each MT spawn / runtime-ready once (status line is sticky).
    private var consumedMtReadyToken = ""
    private var fallbackToSourceOnMtFail = false
    private var lastAppliedMtKey = ""
    /// Win `UsingExistingSub` — sidecar / embedded soft-sub; skip Engine ASR.
    var usingExistingSub = false
    var externalSubOrigin: ExternalSubOrigin = .none
    var activeExternalSubPath: String?
    var onlineSubtitleBusy = false
    var onlinePickContinuation: CheckedContinuation<OnlineSubtitleResult?, Never>?
    /// Display mode to restore after a temporary MT-failure fallback. Not persisted.
    private var subtitleModeBeforeMtFallback: SubtitleDisplayMode?
    /// `asr_model_ready` is sticky until the next status; only restart ASR once.
    private var consumedAsrReady = false
    private var settingsSaveTask: Task<Void, Never>?
    private var chromeDeadline = Date.distantPast
    private let sceneTone = SceneToneController()
    private var sceneToneFollowPaused = false
    private var gradeBeforeCompare: ColorGradeParams?
    private var lutBeforeCompare: String?
    private var seekQuietUntil = Date.distantPast

    /// True while `open(path:)` is in progress (wait overlay may show before mediaPath is set).
    var isOpeningMedia: Bool { openInFlight }

    init() {
        if let mode = SubtitleDisplayMode(rawValue: settings.subtitleMode) {
            subtitleMode = mode
        }
        // Nested stores must invalidate Commands / menus when their @Published change.
        // mpv time-pos fires ~5 Hz — do NOT forward every tick (rebuilds menus + chrome).
        // Views that need the playhead observe `mpv` directly (transport scrubber).
        mpv.objectWillChange
            .throttle(for: .milliseconds(500), scheduler: RunLoop.main, latest: true)
            .sink { [weak self] _ in
                // Only fan out when pause/media identity likely changed — position alone
                // is already on MpvPlayer for the scrubber.
                self?.objectWillChange.send()
            }
            .store(in: &cancellables)
        for child in [playlist.objectWillChange, favorites.objectWillChange, recent.objectWillChange, lan.objectWillChange] as [ObservableObjectPublisher] {
            child
                .receive(on: RunLoop.main)
                .sink { [weak self] _ in self?.objectWillChange.send() }
                .store(in: &cancellables)
        }
        engine.onSubtitleArtifact = { [weak self] path in
            Task { @MainActor in
                self?.scheduleSubtitleReload(preferredPath: path)
            }
        }
        engine.onNeedModel = { [weak self] kind, _ in
            Task { @MainActor in
                self?.handleNeedModel(kind: kind)
            }
        }
        // Engine frontiers used to forward every ~120ms into session → material chrome
        // recomposite over the video. Mirror status only; views already observe `engine`.
        engine.objectWillChange
            .throttle(for: .milliseconds(800), scheduler: RunLoop.main, latest: true)
            .sink { [weak self] _ in
                self?.mirrorEngineStatusIfNeeded()
            }
            .store(in: &cancellables)
        mpv.onEof = { [weak self] in
            Task { @MainActor in
                guard let self else { return }
                let gen = self.openGeneration
                self.persistPositionIfNeeded(clear: true)
                self.statusText = "End of media"
                guard self.settings.autoPlayNext == true else { return }
                guard self.openGeneration == gen else { return }
                await self.playNextIfAny()
            }
        }
        mpv.onPositionChanged = { [weak self] pos in
            guard let self else { return }
            self.subtitleGate.onPlaybackPosition(pos)
            self.sceneTone.onPlaybackClock(
                position: pos,
                paused: self.mpv.paused,
                mediaGeneration: self.openGeneration
            )
        }
        subtitleGate.applySubtitle = { [weak self] path, reload in
            guard let self else { return }
            await self.mpv.setSubtitle(path: path, reloadIfSame: reload)
        }
        wireSceneTone()
        LutPresets.ensureInstalled()
        Task { await mpv.setVolume(settings.volume) }
        applyAlwaysOnTop()
    }

    private func wireSceneTone() {
        sceneTone.configure(
            isEnabled: { [weak self] in self?.settings.sceneToneEnabled == true },
            preference: { [weak self] in self?.settings.sceneTonePref ?? .natural },
            intensity: { [weak self] in self?.settings.sceneToneIntensityValue ?? .medium },
            followEnabled: { [weak self] in self?.settings.sceneToneFollow == true },
            followPaused: { [weak self] in self?.sceneToneFollowPaused == true || self?.sceneToneComparing == true },
            isAlive: { [weak self] in self?.mpv.isRunning == true },
            getPosition: { [weak self] in self?.mpv.position ?? 0 },
            isPaused: { [weak self] in self?.mpv.paused ?? true },
            isSeekQuiet: { [weak self] in
                guard let self else { return true }
                return Date() < self.seekQuietUntil
            },
            tryCaptureFrame: { [weak self] path in
                guard let self else { return false }
                return await self.mpv.screenshotToFile(path)
            },
            onApply: { [weak self] grade, lut, _, announce, gen in
                guard let self, gen == self.openGeneration else { return }
                Task { @MainActor in
                    guard self.openGeneration == gen else { return }
                    await self.applySceneToneResult(grade: grade, lutPath: lut, announce: announce)
                }
            },
            onStatus: { [weak self] state in
                self?.sceneToneUi = state
            },
            onLog: { [weak self] line in
                self?.statusText = line
            }
        )
    }

    func onGLReady(_ view: MpvOpenGLView) {
        mpv.attachGLView(view)
    }

    /// Disk scan is expensive — only refresh on open / sidecar changes, never from SwiftUI body.
    func refreshLocalSidecars(for mediaPath: String?) {
        guard let mediaPath, !mediaPath.isEmpty, !mediaPath.contains("://") else {
            cachedLocalSidecars = []
            return
        }
        cachedLocalSidecars = SidecarSubtitleDiscovery.findAll(mediaPath: mediaPath)
    }

    /// Clear spurious wait card when no media is open (e.g. after launch Engine ping).
    func clearIdleWaitOverlay() {
        guard !hasOpenMedia else { return }
        subtitleWaitPhase = .idle
        isHoldingForSubtitles = false
    }

    func noteAppDeactivated() {
        showChrome()
        hideChromeTask?.cancel()
        hideChromeTask = nil
        persistPositionIfNeeded()
    }

    func handleAppActivated() {
        showChrome()
        isFullscreen = PlayerFullscreen.isFullscreen
        Task { await mpv.nudgePresentation() }
    }

    func open(path: String) async {
        openGeneration &+= 1
        let gen = openGeneration
        openInFlight = true
        defer {
            if openGeneration == gen { openInFlight = false }
        }

        showChrome()
        subtitleWaitReleased = false
        usingExistingSub = false
        externalSubOrigin = .none
        activeExternalSubPath = nil
        consumedAsrReady = false
        subtitleReloadTask?.cancel()
        subtitleGate.reset()
        if let saved = SubtitleDisplayMode(rawValue: settings.subtitleMode) {
            subtitleMode = saved
        }
        subtitleModeBeforeMtFallback = nil
        beginSubtitleWait(.opening)
        statusText = "正在打开视频…"
        persistPositionIfNeeded()
        sceneTone.cancel()
        sceneToneFollowPaused = false
        sceneToneComparing = false
        gradeBeforeCompare = nil
        try? await engine.cancel()
        autoModelDownloadStarted = false
        autoMtDownloadStarted = false
        mtAsrRestartArmed = false
        mtRestartInFlight = false
        consumedMtReadyToken = ""
        fallbackToSourceOnMtFail = false
        if isRecording {
            await mpv.stopRecording()
            isRecording = false
            recordPath = nil
        }

        if !mpv.glReady {
            for _ in 0..<50 {
                try? await Task.sleep(nanoseconds: 40_000_000)
                if openGeneration != gen { return }
                if mpv.glReady { break }
            }
        }
        guard openGeneration == gen else { return }
        guard mpv.glReady else {
            statusText = MpvError.viewNotReady.localizedDescription
            hideSubtitleWaitCard()
            return
        }

        // Win SubtitleSourceKind branching for sidecar discovery before loadfile.
        let pref = settings.subtitleSourceKind
        var preferredSidecar: String? = nil
        if pref == .local {
            preferredSidecar = SidecarSubtitleDiscovery.findPreferred(mediaPath: path)
        } else if pref == .live, settings.preferExternalSubtitle {
            preferredSidecar = SidecarSubtitleDiscovery.findPreferred(mediaPath: path)
        }
        var preferExternalMissed = false
        if preferredSidecar == nil, pref == .live, settings.preferExternalSubtitle {
            preferExternalMissed = true
        }

        do {
            if !mpv.isRunning {
                try await mpv.start()
            }
            guard openGeneration == gen else { return }
            try await mpv.loadFile(path, subtitlePath: preferredSidecar)
            guard openGeneration == gen else { return }
            await mpv.setVolume(settings.volume)
            guard openGeneration == gen else { return }
            await mpv.applyPlaybackDefaults(
                hwDec: settings.hwDec,
                videoFit: settings.videoFit,
                speed: settings.defaultSpeed
            )
            guard openGeneration == gen else { return }
            await mpv.applySubtitleAppearance(
                font: settings.subFont,
                size: settings.subFontSize,
                border: settings.subBorderSize,
                marginY: settings.subMarginY,
                bold: settings.subBold,
                delay: settings.subDelaySec,
                visible: settings.subVisibleOnStart
            )
            guard openGeneration == gen else { return }
            sceneToneComparing = false
            gradeBeforeCompare = nil
            await applyCurrentPicture(mediaPath: path)
            guard openGeneration == gen else { return }
            maybeExpandPlaylistWithFolder(around: path)
            playlist.activate(path)
            recent.remember(
                path,
                enabled: settings.rememberRecentFiles,
                limit: settings.recentFilesMax
            )
            refreshLocalSidecars(for: path)
            subPaths = SubtitleTrackResolver.resolve(mediaPath: path)
            startSubtitlePolling(for: path)
            startPositionPersistence()

            let knownDuration = await mpv.waitForDuration(timeoutMs: 2500)
            guard openGeneration == gen else { return }

            var asrStartFrom: Double? = nil
            if settings.rememberPosition, let resume = PlaybackPositionStore.position(for: path), resume > 1 {
                await mpv.seek(to: resume)
                asrStartFrom = resume
                statusText = "续播 · \(URL(fileURLWithPath: path).lastPathComponent)"
            } else {
                statusText = "已打开 · \(URL(fileURLWithPath: path).lastPathComponent)"
            }

            // ── Off: no ASR / online / local ──
            if pref == .off {
                await setSubtitleMode(.off)
                finishOpenWithoutAsr(
                    status: "字幕已关闭 · 不自动原文提取/翻译/在线查找",
                    mediaPath: path,
                    duration: knownDuration,
                    generation: gen
                )
                return
            }

            // ── Online fetch when no sidecar (Online always; Live if setting on) ──
            var existing = preferredSidecar
            var onlineFetched: String? = nil
            if existing == nil, pref == .online || (pref == .live && settings.fetchOnlineSubtitles) {
                hideSubtitleWaitCard()
                statusText = "正在搜索在线字幕…"
                if let pick = await presentOnlineSubtitlePicker(mediaPath: path) {
                    do {
                        onlineFetched = try await OnlineSubtitleClient.downloadAndSave(
                            pick: pick,
                            mediaPath: path
                        )
                        existing = onlineFetched
                        refreshLocalSidecars(for: path)
                    } catch {
                        statusText = "联网字幕失败 · \(error.localizedDescription)"
                    }
                } else if pref == .online {
                    finishOpenWithoutAsr(
                        status: "在线字幕无匹配 · 不自动原文提取",
                        mediaPath: path,
                        duration: knownDuration,
                        generation: gen
                    )
                    return
                }
            }
            guard openGeneration == gen else { return }

            if let sidecar = existing {
                usingExistingSub = true
                externalSubOrigin = onlineFetched != nil ? .online : .local
                activeExternalSubPath = sidecar
                await mpv.setSubtitle(path: sidecar)
                let label = onlineFetched != nil ? "联网字幕已加载" : "使用现有字幕"
                finishOpenWithExistingSub(
                    status: "\(label) · \(URL(fileURLWithPath: sidecar).lastPathComponent)",
                    mediaPath: path,
                    duration: knownDuration,
                    generation: gen
                )
                return
            }

            // Local = sidecar only — never silent ASR.
            if pref == .local {
                finishOpenWithoutAsr(
                    status: "仅本地字幕 · 同目录无成片 · 不自动原文提取",
                    mediaPath: path,
                    duration: knownDuration,
                    generation: gen
                )
                return
            }

            if pref == .online {
                finishOpenWithoutAsr(
                    status: "在线字幕无匹配 · 不自动原文提取",
                    mediaPath: path,
                    duration: knownDuration,
                    generation: gen
                )
                return
            }

            // Embedded soft-sub only for Live when no sidecar (optional convenience).
            if await mpv.hasEmbeddedSoftSubs(timeoutMs: 1200) {
                guard openGeneration == gen else { return }
                if await mpv.selectEmbeddedSoftSubs() {
                    usingExistingSub = true
                    externalSubOrigin = .local
                    finishOpenWithExistingSub(
                        status: "使用内置字幕 · 直接播放",
                        mediaPath: path,
                        duration: knownDuration,
                        generation: gen
                    )
                    return
                }
            }
            guard openGeneration == gen else { return }

            await applySubtitleMode()

            if !settings.autoStartPreview {
                finishOpenWithoutAsr(
                    status: "已打开 · 未自动启动原文提取（可在设置开启）",
                    mediaPath: path,
                    duration: knownDuration,
                    generation: gen
                )
                return
            }

            if preferExternalMissed {
                statusText = "无同目录字幕 · 已改用实时识别"
            }

            let waitZh = shouldWaitForFirstZh()
            let autoPlay = settings.autoPlayOnOpen && !waitZh
            if waitZh {
                await mpv.setPaused(true)
                isHoldingForSubtitles = true
                bumpChrome()
                beginSubtitleWait(.connectingEngine)
            } else {
                endSubtitleWait(resume: autoPlay)
                if !autoPlay {
                    await mpv.setPaused(true)
                }
            }

            do {
                try await engine.configure(
                    dataRoot: SubtitleTrackResolver.defaultDataRoot().path,
                    llmBaseUrl: ManagedMt.v1Url,
                    managedMt: true,
                    translateModelId: settings.translateModelId
                )
                guard openGeneration == gen else { return }
                if waitZh, !subtitleWaitReleased {
                    beginSubtitleWait(.checkingModels)
                }
                try await engine.open(
                    media: path,
                    translate: settings.translateEnabled,
                    src: settings.sourceLang,
                    tgt: settings.translateTarget,
                    startFrom: asrStartFrom,
                    duration: knownDuration > 1 ? knownDuration : nil,
                    llmBaseUrl: engine.llmBaseUrl ?? ManagedMt.v1Url,
                    managedMt: true,
                    translateModelId: settings.translateModelId
                )
                guard openGeneration == gen else { return }
                subPaths = SubtitleTrackResolver.resolve(mediaPath: path)
                await applySubtitleMode()
                if waitZh, !subtitleWaitReleased {
                    beginSubtitleWait(.startingAsr)
                    mirrorEngineStatusIfNeeded()
                    evaluateSubtitleWaitProgress()
                }
                maybeRequestSceneTone(mediaPath: path, duration: knownDuration, generation: gen)
            } catch {
                guard openGeneration == gen else { return }
                statusText = "播放中 · 引擎: \(error.localizedDescription)"
                engine.reportFailure(error.localizedDescription)
                if waitZh, !subtitleWaitReleased {
                    beginSubtitleWait(.failed(message: error.localizedDescription))
                }
                maybeRequestSceneTone(mediaPath: path, duration: knownDuration, generation: gen)
            }
        } catch {
            guard openGeneration == gen else { return }
            statusText = error.localizedDescription
            engine.reportFailure(error.localizedDescription)
            if !subtitleWaitReleased {
                beginSubtitleWait(.failed(message: error.localizedDescription))
            }
            return
        }
    }

    /// Win `ShouldWaitForFirstZh` — gated by AutoPlay + AutoStart + MT + zh/dual + !PlayImmediately.
    func shouldWaitForFirstZh() -> Bool {
        guard settings.autoPlayOnOpen, settings.autoStartPreview else { return false }
        guard settings.translateEnabled else { return false }
        guard subtitleMode == .zh || subtitleMode == .dual else { return false }
        if settings.sourceLang == "en" { return false }
        return !settings.playImmediatelyOnOpen
    }

    private func finishOpenWithExistingSub(
        status: String,
        mediaPath: String,
        duration: Double,
        generation: Int
    ) {
        statusText = status
        endSubtitleWait(resume: settings.autoPlayOnOpen)
        if !settings.autoPlayOnOpen {
            schedulePause(true)
        }
        bumpChrome()
        maybeRequestSceneTone(mediaPath: mediaPath, duration: duration, generation: generation)
    }

    private func finishOpenWithoutAsr(
        status: String,
        mediaPath: String,
        duration: Double,
        generation: Int
    ) {
        statusText = status
        endSubtitleWait(resume: settings.autoPlayOnOpen)
        if !settings.autoPlayOnOpen {
            schedulePause(true)
        }
        bumpChrome()
        maybeRequestSceneTone(mediaPath: mediaPath, duration: duration, generation: generation)
    }

    private func maybeRequestSceneTone(mediaPath: String, duration: Double, generation: Int) {
        // Win: request when SceneToneEnabled; AutoOnOpen only flips the default enable at open.
        guard settings.sceneToneEnabled || settings.sceneToneAutoOnOpen else { return }
        if settings.sceneToneAutoOnOpen, !settings.sceneToneEnabled {
            settings.sceneToneEnabled = true
            scheduleSettingsSave()
        }
        sceneTone.request(mediaPath: mediaPath, mediaGeneration: generation, durationHintSec: duration)
    }

    func applyCurrentPicture(mediaPath: String?) async {
        let lut = LutSidecar.resolve(
            mediaPath: mediaPath,
            settingsLut: settings.lutPath,
            autoSidecar: settings.lutAutoSidecar
        )
        await mpv.applyColorGrade(settings.colorGrade, enhance: settings.enhance, lutPath: lut ?? "")
    }

    private func applySceneToneResult(grade: ColorGradeParams, lutPath: String?, announce: Bool) async {
        guard !sceneToneComparing else { return }
        // Apply live to the picture only — never persist over the user's saved grade.
        if let lutPath, !lutPath.isEmpty {
            await mpv.applyColorGrade(grade, enhance: settings.enhance, lutPath: lutPath)
        } else {
            let sidecar = LutSidecar.resolve(
                mediaPath: mpv.mediaPath,
                settingsLut: settings.lutPath,
                autoSidecar: settings.lutAutoSidecar
            )
            await mpv.applyColorGrade(grade, enhance: settings.enhance, lutPath: sidecar ?? "")
        }
        if announce {
            bumpChrome()
        }
    }

    func toggleSceneTone() async {
        settings.sceneToneEnabled.toggle()
        settings.save()
        if settings.sceneToneEnabled {
            sceneToneFollowPaused = false
            sceneTone.requestNow(
                mediaPath: mpv.mediaPath,
                mediaGeneration: openGeneration,
                durationHintSec: mpv.duration
            )
            statusText = "场景影调 · 开"
        } else {
            sceneTone.cancel()
            await applyCurrentPicture(mediaPath: mpv.mediaPath)
            statusText = "场景影调 · 关"
        }
        bumpChrome()
    }

    func setSceneTonePreference(_ pref: SceneTonePreference) async {
        settings.sceneTonePref = pref
        settings.sceneToneEnabled = true
        settings.save()
        sceneToneFollowPaused = false
        sceneTone.requestNow(
            mediaPath: mpv.mediaPath,
            mediaGeneration: openGeneration,
            durationHintSec: mpv.duration
        )
        statusText = "影调 · \(pref.label)"
        bumpChrome()
    }

    func setSceneToneIntensity(_ intensity: SceneToneIntensity) async {
        settings.sceneToneIntensityValue = intensity
        settings.save()
        if settings.sceneToneEnabled {
            sceneTone.requestNow(
                mediaPath: mpv.mediaPath,
                mediaGeneration: openGeneration,
                durationHintSec: mpv.duration
            )
        }
        statusText = "影调强度 · \(intensity.label)"
        bumpChrome()
    }

    func beginSceneToneCompare() async {
        guard hasMedia, !sceneToneComparing else { return }
        gradeBeforeCompare = settings.colorGrade
        lutBeforeCompare = LutSidecar.resolve(
            mediaPath: mpv.mediaPath,
            settingsLut: settings.lutPath,
            autoSidecar: settings.lutAutoSidecar
        )
        sceneToneComparing = true
        sceneTone.abortInFlight()
        await mpv.applyNeutralCompare()
        statusText = "对比 · 原片"
        bumpChrome()
    }

    func endSceneToneCompare() async {
        guard sceneToneComparing else { return }
        sceneToneComparing = false
        if let grade = gradeBeforeCompare {
            await mpv.applyColorGrade(grade, enhance: settings.enhance, lutPath: lutBeforeCompare ?? "")
        } else {
            await applyCurrentPicture(mediaPath: mpv.mediaPath)
        }
        gradeBeforeCompare = nil
        lutBeforeCompare = nil
        statusText = "对比结束"
        bumpChrome()
    }

    /// Manual grade edit pauses follow until next scene-tone request.
    func noteManualGradeEdit() {
        sceneToneFollowPaused = true
        sceneTone.abortInFlight()
        sceneTone.notifyUiRefresh()
    }

    func openMany(_ paths: [String]) async {
        guard let first = paths.first else { return }
        playlist.replace(paths)
        await open(path: first)
    }

    func playNextIfAny() async {
        guard let next = playlist.peekNext() else { return }
        await open(path: next)
    }

    func playPreviousIfAny() async {
        guard let prev = playlist.peekPrevious() else { return }
        await open(path: prev)
    }

    func togglePause() async {
        if isHoldingForSubtitles, subtitleWaitPhase.isActive {
            skipSubtitleWait()
            return
        }
        await mpv.togglePause()
        bumpChrome()
    }

    /// Windows「不等了，立即播放」— dismiss wait overlay and start playback.
    func skipSubtitleWait() {
        subtitleWaitReleased = true
        isHoldingForSubtitles = false
        subtitleWaitPhase = .idle
        statusText = "已跳过等待，开始播放"
        schedulePause(false)
        bumpChrome()
    }

    func retryRuntimeDownload() async {
        autoModelDownloadStarted = false
        subtitleWaitReleased = false
        beginSubtitleWait(.downloadingModel(detail: "准备下载…"))
        await downloadAsrModel()
    }

    func stopPlayback() async {
        persistPositionIfNeeded()
        openGeneration &+= 1
        usingExistingSub = false
        subtitlePollTask?.cancel()
        subtitlePollTask = nil
        positionPersistTask?.cancel()
        positionPersistTask = nil
        subtitleReloadTask?.cancel()
        subtitleReloadTask = nil
        sceneTone.cancel()
        sceneToneComparing = false
        cachedLocalSidecars = []
        if isRecording {
            await mpv.stopRecording()
            isRecording = false
            recordPath = nil
        }
        try? await engine.cancel()
        await mpv.stopPlayback()
        hideSubtitleWaitCard()
        subtitleWaitReleased = true
        statusText = "Stopped"
        showChrome()
    }

    func userSeek(to seconds: Double) async {
        seekQuietUntil = Date().addingTimeInterval(0.9)
        await mpv.seek(to: seconds)
        if engine.mediaPath != nil, !usingExistingSub {
            try? await engine.seek(position: seconds)
        }
        await flushSubtitleGateIfNeeded()
        bumpChrome()
    }

    func seekRelative(_ delta: Double) async {
        seekQuietUntil = Date().addingTimeInterval(0.9)
        await mpv.seekRelative(delta)
        if engine.mediaPath != nil, !usingExistingSub {
            try? await engine.seek(position: mpv.position)
        }
        await flushSubtitleGateIfNeeded()
        bumpChrome()
    }

    func seekToStart() async { await userSeek(to: 0) }
    func seekToEnd() async {
        guard mpv.duration > 1 else { return }
        await userSeek(to: max(0, mpv.duration - 0.5))
    }

    func toggleMute() async {
        await mpv.toggleMute()
        statusText = mpv.muted ? "静音" : "取消静音"
        bumpChrome()
    }

    func adjustVolume(_ delta: Int) async {
        await mpv.adjustVolume(delta)
        settings.volume = mpv.volume
        scheduleSettingsSave()
        bumpChrome()
    }

    func cycleSpeed(forward: Bool) async {
        await mpv.cycleSpeed(forward: forward)
        statusText = String(format: "速度 · %.2gx", mpv.speed)
        bumpChrome()
    }

    func frameStep(forward: Bool) async {
        await mpv.frameStep(forward: forward)
        bumpChrome()
    }

    func toggleEnhance() async {
        settings.enhance.toggle()
        settings.save()
        await mpv.applyColorGrade(settings.colorGrade, enhance: settings.enhance)
        statusText = settings.enhance ? "画质增强 · 开" : "画质增强 · 关"
        bumpChrome()
    }

    func takeScreenshot() async {
        if let path = await mpv.takeScreenshot(directory: settings.resolvedScreenshotDirectory) {
            statusText = "截图已保存 · \(URL(fileURLWithPath: path).lastPathComponent)"
        } else {
            statusText = "截图失败"
        }
        bumpChrome()
    }

    func applyWindowAspectLock(_ locked: Bool) {
        guard !PlayerFullscreen.isGeometryTransitioning else { return }
        guard let window = NSApp.keyWindow ?? NSApp.windows.first(where: { $0.canBecomeMain }) else { return }
        // Immersive maximize must keep aspect unlocked or setFrame fights AppKit.
        if PlayerFullscreen.isFullscreen {
            TransubClearWindowAspectRatio(window)
            return
        }
        if locked {
            let aspect: NSSize
            if mpv.duration > 0, let ratio = mpv.videoAspectRatio, ratio > 0.1 {
                aspect = NSSize(width: ratio, height: 1)
            } else {
                aspect = NSSize(width: 16, height: 9)
            }
            window.aspectRatio = aspect
        } else {
            TransubClearWindowAspectRatio(window)
        }
    }

    func toggleFullscreen() {
        // State is updated by .transubImmersiveFullscreenChanged after GL resumes —
        // do not poll mid-transition (that races setFrame + render pump).
        PlayerFullscreen.toggle()
    }

    func exitFullscreenIfNeeded() {
        guard isFullscreen || PlayerFullscreen.isFullscreen else { return }
        PlayerFullscreen.exitIfNeeded()
    }

    func applyAlwaysOnTop() {
        let level: NSWindow.Level = settings.alwaysOnTop ? .floating : .normal
        for window in NSApp.windows where window.canBecomeMain && !window.isSheet {
            window.level = level
        }
    }

    func restartAsrFromPlayhead() async {
        guard !usingExistingSub else { return }
        let gen = openGeneration
        let dur = mpv.duration > 1 ? mpv.duration : nil
        let position = mpv.position
        guard openGeneration == gen else { return }
        try? await engine.restartFromPlayhead(position: position, settings: settings, duration: dur)
        guard openGeneration == gen else { return }
        statusText = "ASR restart · \(format(position))"
    }

    /// Transport-bar / Settings: change ASR source language.
    func setSourceLanguage(_ raw: String) async {
        let lang = LanguageOptions.normalizeSource(raw)
        guard lang != LanguageOptions.normalizeSource(settings.sourceLang) else { return }

        let shouldRestart = hasOpenMedia && !usingExistingSub && settings.autoStartPreview
        var fromPlayhead = false
        if shouldRestart {
            switch confirmSourceLanguageRestart(displayName: LanguageOptions.sourceOption(for: lang).fullLabel) {
            case .abort:
                return
            case .fromPlayhead:
                fromPlayhead = true
            case .fullRestart:
                fromPlayhead = false
            }
        }

        settings.sourceLang = lang
        settings.save()
        statusText = "片源语 · \(LanguageOptions.sourceOption(for: lang).fullLabel)"
        bumpChrome()

        guard shouldRestart, let path = mpv.mediaPath else { return }
        if fromPlayhead {
            await restartAsrFromPlayhead()
        } else {
            // Full reopen from start of media (keep list / resume flag off for this pass).
            let remember = settings.rememberPosition
            settings.rememberPosition = false
            defer { settings.rememberPosition = remember }
            await open(path: path)
        }
    }

    /// Transport-bar / Settings: change MT target language.
    func setTranslateTarget(_ raw: String) async {
        let tgt = LanguageOptions.normalizeTarget(raw)
        guard tgt != LanguageOptions.normalizeTarget(settings.translateTarget) else { return }
        settings.translateTarget = tgt
        if !settings.translateEnabled {
            settings.translateEnabled = true
        }
        settings.save()
        statusText = "译文语 · \(LanguageOptions.targetOption(for: tgt).fullLabel)"
        bumpChrome()

        lastAppliedMtKey = "\(settings.translateEnabled)|\(settings.translateTarget)|\(settings.translateModelId)"
        guard hasOpenMedia, !usingExistingSub, settings.autoStartPreview, settings.translateEnabled else { return }
        if !ManagedMtModels.isReady(settings.translateModelId) {
            Task { await downloadMtRuntime(modelId: settings.translateModelId) }
        } else {
            await ensureManagedMt()
            await restartAsrFromPlayhead()
        }
    }

    private enum SourceLangRestartChoice {
        case abort, fullRestart, fromPlayhead
    }

    private func confirmSourceLanguageRestart(displayName: String) -> SourceLangRestartChoice {
        let alert = NSAlert()
        alert.messageText = "切换片源语言"
        alert.informativeText = "将片源语改为「\(displayName)」并重新识别？\n\n「从头」会清空当前识别进度；「从播放头」保留已识别部分。"
        alert.alertStyle = .informational
        alert.addButton(withTitle: "从头重新识别")
        alert.addButton(withTitle: "从播放头")
        alert.addButton(withTitle: "取消")
        switch alert.runModal() {
        case .alertFirstButtonReturn: return .fullRestart
        case .alertSecondButtonReturn: return .fromPlayhead
        default: return .abort
        }
    }

    func setSubtitleMode(_ mode: SubtitleDisplayMode) async {
        subtitleModeBeforeMtFallback = nil
        subtitleMode = mode
        settings.subtitleMode = mode.rawValue
        settings.save()
        await applySubtitleMode()
        statusText = "Subtitle · \(mode.label)"
        bumpChrome()
    }

    func downloadAsrModel() async {
        if engine.modelDownloads.asr.isActive { return }
        do {
            try await engine.downloadAsrModel()
            showDownloadTrack(engine.modelDownloads.asr)
        } catch {
            showDownloadTrack(engine.modelDownloads.asr)
        }
    }

    func downloadMtRuntime(modelId: String? = nil) async {
        if engine.modelDownloads.mt.isActive { return }
        autoMtDownloadStarted = true
        let id = ManagedMtModels.normalize(modelId ?? settings.translateModelId)
        settings.translateModelId = id
        do {
            try await engine.downloadMtRuntime(modelId: id)
            showDownloadTrack(engine.modelDownloads.mt)
        } catch {
            autoMtDownloadStarted = false
            showDownloadTrack(engine.modelDownloads.mt)
        }
    }

    /// Push the current download track into the status line and, when a video is open, the wait card.
    private func showDownloadTrack(_ track: ModelDownloadTrack) {
        if !track.statusText.isEmpty {
            statusText = track.statusText
        }
        guard hasOpenMedia || openInFlight, !subtitleWaitReleased else { return }
        if track.isFailed {
            beginSubtitleWait(.failed(message: track.failureDetail))
            autoModelDownloadStarted = false
            autoMtDownloadStarted = false
        } else if track.isActive {
            holdPlaybackForBootstrap()
            beginSubtitleWait(.downloadingModel(detail: track.overlayDetail))
        }
    }

    /// Engine download events update the wait card even when the status line is no longer the raw token.
    private func applyModelDownloadFeedback() -> Bool {
        // Engine exit fails the track without a new download event. Refresh a card that is still on "downloading".
        if case .downloadingModel = subtitleWaitPhase {
            if engine.modelDownloads.asr.isFailed {
                showDownloadTrack(engine.modelDownloads.asr)
                return true
            }
            if engine.modelDownloads.mt.isFailed {
                showDownloadTrack(engine.modelDownloads.mt)
                return true
            }
        }
        guard let event = engine.lastEvent, ModelDownloadBoard.isProgressEvent(event) else { return false }
        let track = engine.modelDownloads.track(for: event)
        guard track.isActive || track.isFailed else { return false }
        showDownloadTrack(track)
        return true
    }

    func ensureManagedMt() async {
        guard settings.translateEnabled else { return }
        do {
            try await engine.ensureMt(
                llmBaseUrl: engine.llmBaseUrl ?? ManagedMt.v1Url,
                managedMt: true,
                translateModelId: settings.translateModelId
            )
            statusText = "正在启动本地翻译 · \(ManagedMtModels.spec(for: settings.translateModelId).label)…"
        } catch {
            statusText = error.localizedDescription
        }
    }

    /// Returns true when the status line was an MT-ready event (handled here).
    @discardableResult
    private func handleMtReadyStatus(lower: String) -> Bool {
        // Runner re-probe: "mt_ready:hymt" — never cancel the in-flight ASR job.
        if lower.hasPrefix("mt_ready:") {
            statusText = "翻译服务已连接 · 正在生成译文"
            engine.clearDegraded()
            return true
        }
        let isRuntime = lower.contains("mt runtime ready") || lower == "mt_runtime_ready"
        let isReady = lower == "mt_ready" || lower.hasPrefix("mt_ready ·") || isRuntime
        guard isReady else { return false }

        let id = (engine.lastEvent?.id ?? "").lowercased()
        autoMtDownloadStarted = false
        engine.clearDegraded()
        statusText = "本地翻译服务已就绪 · 正在生成译文"
        if let previous = subtitleModeBeforeMtFallback {
            subtitleModeBeforeMtFallback = nil
            fallbackToSourceOnMtFail = false
            subtitleMode = previous
            Task { await applySubtitleMode() }
        }

        // Sticky status lines re-fire on every mirror — consume each spawn/runtime once.
        let token = "\(id)|\(isRuntime ? "runtime" : "ready")|\(engine.lastEvent?.op ?? "")"
        // job_bind = URL already bound into this open. Only recover after download/spawn.
        let shouldRestart = mtAsrRestartArmed || id == "spawned" || isRuntime
        guard shouldRestart, settings.translateEnabled, hasOpenMedia, !mtRestartInFlight else {
            return true
        }
        guard token != consumedMtReadyToken else { return true }
        consumedMtReadyToken = token
        mtAsrRestartArmed = false
        mtRestartInFlight = true
        if !subtitleWaitReleased {
            beginSubtitleWait(.startingAsr)
        }
        Task {
            await restartAsrFromPlayhead()
            mtRestartInFlight = false
        }
        return true
    }

    private func handleMtDegraded() {
        mtAsrRestartArmed = true
        let reason = engine.degradedReason ?? ""
        if reason.contains("unavailable") {
            statusText = "暂显原文 · 本地翻译未就绪（设置 → 安装翻译运行时）"
        } else if reason.contains("failed") || reason.contains("start_failed") {
            statusText = "暂显原文 · 本地翻译启动失败（设置 → 安装/启动）"
        } else {
            statusText = "暂显原文 · 翻译组件未就绪"
        }
        // Temporary display fallback. Do not write settings — that stuck the next launch on 原文.
        if subtitleModeBeforeMtFallback == nil, subtitleMode != .source {
            subtitleModeBeforeMtFallback = subtitleMode
            fallbackToSourceOnMtFail = true
            subtitleMode = .source
            Task { await applySubtitleMode() }
        }
        // Win OnZhTranslationFailed finishes WaitZh even mid-connect/download.
        if !subtitleWaitReleased {
            endSubtitleWait()
        }
    }

    private func handleNeedModel(kind: String) {
        let k = kind.lowercased()
        if k == "mt" || k == "llm" || k == "gguf" || k == "llama" {
            guard settings.translateEnabled else { return }
            let id = ManagedMtModels.normalize(engine.lastEvent?.id ?? settings.translateModelId)
            settings.translateModelId = id
            let spec = ManagedMtModels.spec(for: id)
            statusText = "未找到翻译模型 · 正在下载 \(spec.label)（\(spec.sizeHint)）"
            if hasOpenMedia || openInFlight {
                holdPlaybackForBootstrap()
                beginSubtitleWait(.downloadingModel(detail: spec.label))
            }
            mtAsrRestartArmed = true
            if !autoMtDownloadStarted {
                autoMtDownloadStarted = true
                Task { await downloadMtRuntime(modelId: id) }
            }
            return
        }

        // ASR / whisper
        statusText = "未找到识别模型 · 正在下载 whisper turbo（约 1.6 GB）"
        if hasOpenMedia || openInFlight {
            holdPlaybackForBootstrap()
            beginSubtitleWait(.downloadingModel(detail: "连接镜像…"))
        }
        if !autoModelDownloadStarted {
            autoModelDownloadStarted = true
            Task { await downloadAsrModel() }
        }
    }

    func toggleFavorite() {
        guard let path = mpv.mediaPath ?? engine.mediaPath else { return }
        favorites.toggle(path)
        statusText = favorites.contains(path) ? "Added to favorites" : "Removed from favorites"
    }

    func toggleLanShare() {
        guard let path = mpv.mediaPath else {
            statusText = "Open a file before LAN share"
            return
        }
        if lan.isRunning {
            lan.stop()
            statusText = "LAN share stopped"
        } else {
            let port = UInt16(clamping: settings.lanSharePort)
            lan.start(sharing: path, preferredPort: port == 0 ? 8765 : port)
            statusText = lan.urlText.isEmpty ? "LAN share starting…" : "LAN · \(lan.urlText)"
        }
    }

    /// Start LAN share on launch when the setting is on and media is already open.
    func applyLanShareOnLaunchIfNeeded() {
        guard settings.lanShareEnabled, !lan.isRunning else { return }
        guard let path = mpv.mediaPath else { return }
        let port = UInt16(clamping: settings.lanSharePort)
        lan.start(sharing: path, preferredPort: port == 0 ? 8765 : port)
    }

    func toggleRecording() async {
        if isRecording {
            await mpv.stopRecording()
            isRecording = false
            statusText = "Recording saved · \(recordPath ?? "")"
            recordPath = nil
            return
        }
        guard let media = mpv.mediaPath else { return }
        let dir = SubtitleTrackResolver.defaultDataRoot().appendingPathComponent("recordings", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let name = URL(fileURLWithPath: media).deletingPathExtension().lastPathComponent
        let out = dir.appendingPathComponent("\(name)-\(Int(Date().timeIntervalSince1970)).ts").path
        recordPath = out
        await mpv.startRecording(to: out)
        isRecording = true
        statusText = "Recording…"
    }

    func applySettings() async {
        settings.save()
        applyAlwaysOnTop()
        applyWindowAspectLock(settings.lockWindowAspectRatio)
        settings.translateModelId = ManagedMtModels.normalize(settings.translateModelId)
        try? await engine.configure(
            llmBaseUrl: settings.resolvedTranslateUrl,
            managedMt: true,
            translateModelId: settings.translateModelId
        )
        await mpv.setVolume(settings.volume)
        await mpv.applyPlaybackDefaults(
            hwDec: settings.hwDec,
            videoFit: settings.videoFit,
            speed: settings.defaultSpeed
        )
        await mpv.applySubtitleAppearance(
            font: settings.subFont,
            size: settings.subFontSize,
            border: settings.subBorderSize,
            marginY: settings.subMarginY,
            bold: settings.subBold,
            delay: settings.subDelaySec,
            visible: settings.subVisibleOnStart || mpv.subtitlesVisible
        )
        if sceneToneComparing {
            await endSceneToneCompare()
        }
        await applyCurrentPicture(mediaPath: mpv.mediaPath)
        if settings.sceneToneEnabled {
            sceneToneFollowPaused = false
            sceneTone.requestNow(
                mediaPath: mpv.mediaPath,
                mediaGeneration: openGeneration,
                durationHintSec: mpv.duration
            )
        } else {
            sceneTone.cancel()
        }
        let mtKey = "\(settings.translateEnabled)|\(settings.translateTarget)|\(settings.translateModelId)"
        if mtKey != lastAppliedMtKey, hasOpenMedia, settings.translateEnabled, !usingExistingSub {
            lastAppliedMtKey = mtKey
            mtAsrRestartArmed = true
            if !ManagedMtModels.isReady(settings.translateModelId) {
                Task { await downloadMtRuntime(modelId: settings.translateModelId) }
            } else {
                Task {
                    await ensureManagedMt()
                    await restartAsrFromPlayhead()
                }
            }
        } else {
            lastAppliedMtKey = mtKey
        }
        statusText = "Settings applied"
    }

    /// When opening a single local file, optionally fold sibling media into the playlist.
    private func maybeExpandPlaylistWithFolder(around path: String) {
        guard settings.addSameFolderToPlaylist else { return }
        guard !path.contains("://") else { return }
        // openMany already built a multi-item list — don't clobber it.
        if playlist.items.count > 1, playlist.items.contains(path) { return }
        let gen = openGeneration
        Task { [weak self] in
            let siblings = await Task.detached(priority: .utility) {
                MediaFolderPlaylist.siblingsIncluding(path: path)
            }.value
            guard let self, self.openGeneration == gen, let siblings else { return }
            if self.playlist.items.count > 1, self.playlist.items.contains(path) { return }
            self.playlist.replace(siblings)
            self.playlist.activate(path)
        }
    }

    func shutdown() async {
        persistPositionIfNeeded()
        settingsSaveTask?.cancel()
        settings.save()
        hideChromeTask?.cancel()
        subtitlePollTask?.cancel()
        positionPersistTask?.cancel()
        subtitleReloadTask?.cancel()
        sceneTone.cancel()
        if isRecording { await mpv.stopRecording() }
        lan.stop()
        await mpv.stop()
        await engine.shutdown()
        statusText = "Stopped"
    }

    func showChrome() {
        chromeVisible = true
        hideChromeTask?.cancel()
        hideChromeTask = nil
    }

    func bumpChrome() {
        if !chromeVisible { chromeVisible = true }
        let delay = max(1.0, min(8.0, settings.fullscreenHideDelaySec))
        chromeDeadline = Date().addingTimeInterval(delay)
        guard NSApp.isActive else {
            hideChromeTask?.cancel()
            hideChromeTask = nil
            return
        }
        // Mouse-move calls this constantly. Extend the deadline; don't spawn a task per event.
        guard hideChromeTask == nil else { return }
        hideChromeTask = Task { [weak self] in
            while let self, !Task.isCancelled {
                let remaining = self.chromeDeadline.timeIntervalSinceNow
                if remaining <= 0 {
                    if self.chromeDeadline.timeIntervalSinceNow > 0 { continue }
                    let allowHide = !self.isFullscreen || self.settings.hideChromeInFullscreen
                    if allowHide, NSApp.isActive, self.mpv.isRunning, !self.mpv.paused {
                        self.chromeVisible = false
                    }
                    self.hideChromeTask = nil
                    return
                }
                let slice = min(remaining, 0.3)
                try? await Task.sleep(nanoseconds: UInt64(slice * 1_000_000_000))
            }
        }
    }

    /// Pause/resume that dies if a newer `open` has started. Unawaited tasks used to
    /// unpause the next file.
    func schedulePause(_ paused: Bool) {
        let gen = openGeneration
        Task { [weak self] in
            guard let self, self.openGeneration == gen else { return }
            await self.mpv.setPaused(paused)
        }
    }

    func scheduleSettingsSave() {
        settingsSaveTask?.cancel()
        settingsSaveTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 400_000_000)
            guard let self, !Task.isCancelled else { return }
            self.settings.save()
        }
    }

    func applySubtitleMode() async {
        // Prefer Engine protocol `path` over re-hashing preview dirs (Core PreviewLayout).
        let paths = SubtitleTrackResolver.mergeEngineArtifacts(
            into: subPaths,
            source: engine.sourceSrtPath,
            translated: engine.zhSrtPath,
            dual: engine.dualSrtPath
        )
        subPaths = paths
        let file = SubtitleTrackResolver.file(for: subtitleMode, paths: paths)
        if usingExistingSub {
            // Sidecar / soft-sub session: never call setSubtitle(nil) — that hides embedded tracks.
            if subtitleMode == .off {
                await mpv.setSubtitle(path: nil)
            } else if let file {
                await subtitleGate.flushNow(path: file)
            }
            return
        }
        if subtitleMode == .off {
            subtitleGate.reset()
            await mpv.setSubtitle(path: nil)
        } else if let file {
            // Mode switch / first attach — force load (Windows seek/mode path).
            await subtitleGate.flushNow(path: file)
        } else {
            // No external file: keep muxed soft-subs visible (Win sid=auto). Never blank them.
            await mpv.revealEmbeddedSoftSubsIfAny()
            let engineHint = engine.statusLine
            if engineHint.lowercased().contains("need model") {
                statusText = "未找到识别模型 · 正在准备下载 whisper turbo"
            } else if !engineHint.isEmpty && engine.isRunning {
                statusText = "生成中 · \(subtitleMode.label) · \(engineHint)"
            } else {
                statusText = "生成中 · \(subtitleMode.label) · 字幕会陆续跟上"
            }
        }
        evaluateSubtitleWaitProgress()
    }

    /// Live ASR/MT artifact — Windows playhead-gated reload (not wall-clock sub-reload).
    private func scheduleSubtitleReload(preferredPath: String? = nil) {
        guard !usingExistingSub, subtitleMode != .off else { return }
        let paths = SubtitleTrackResolver.mergeEngineArtifacts(
            into: subPaths,
            source: engine.sourceSrtPath,
            translated: engine.zhSrtPath,
            dual: engine.dualSrtPath
        )
        subPaths = paths
        let file = SubtitleTrackResolver.file(for: subtitleMode, paths: paths) ?? preferredPath
        guard let file, FileManager.default.fileExists(atPath: file) else { return }
        subtitleGate.noteArtifact(path: file)
        evaluateSubtitleWaitProgress()
    }

    private func flushSubtitleGateIfNeeded() async {
        guard !usingExistingSub, subtitleMode != .off else { return }
        let paths = SubtitleTrackResolver.mergeEngineArtifacts(
            into: subPaths,
            source: engine.sourceSrtPath,
            translated: engine.zhSrtPath,
            dual: engine.dualSrtPath
        )
        let file = SubtitleTrackResolver.file(for: subtitleMode, paths: paths)
        await subtitleGate.flushNow(path: file)
    }

    private func refreshSubtitlesFromDisk() async {
        guard engine.mediaPath != nil || mpv.mediaPath != nil else { return }
        let merged = SubtitleTrackResolver.mergeEngineArtifacts(
            into: subPaths,
            source: engine.sourceSrtPath,
            translated: engine.zhSrtPath,
            dual: engine.dualSrtPath
        )
        if merged.source == nil, merged.zh == nil, merged.dual == nil,
           let media = engine.mediaPath ?? mpv.mediaPath {
            subPaths = SubtitleTrackResolver.resolve(mediaPath: media)
        } else {
            subPaths = merged
        }
        await applySubtitleMode()
    }

    private var hasOpenMedia: Bool {
        mpv.mediaPath != nil || engine.mediaPath != nil
    }

    func beginSubtitleWait(_ phase: SubtitleWaitPhase) {
        // Empty home: never show wait card. Allow during openInFlight before mediaPath is set.
        guard phase == .idle || hasOpenMedia || openInFlight else {
            subtitleWaitPhase = .idle
            return
        }
        // User skipped / auto-released: Engine ASR ticks must not re-pop the card.
        if subtitleWaitReleased, phase.isActive {
            return
        }
        subtitleWaitPhase = phase
        if phase.isActive {
            showChrome()
            // Card visible ⇒ must not play underneath.
            isHoldingForSubtitles = true
            if !mpv.paused {
                schedulePause(true)
            }
        }
    }

    private func holdPlaybackForBootstrap() {
        guard !subtitleWaitReleased else { return }
        isHoldingForSubtitles = true
        if !mpv.paused {
            schedulePause(true)
        }
    }

    /// Hide the wait card without marking the open as "user skipped / coverage reached".
    /// Use this for interim dismissals (online picker, opening → next phase).
    func hideSubtitleWaitCard() {
        subtitleWaitPhase = .idle
        isHoldingForSubtitles = false
    }

    /// Final release: skip button or coverage reached. Suppresses later wait re-arms.
    func endSubtitleWait(resume: Bool? = nil) {
        let shouldResume = resume ?? (isHoldingForSubtitles || subtitleWaitPhase.isActive)
        subtitleWaitReleased = true
        subtitleWaitPhase = .idle
        isHoldingForSubtitles = false
        if shouldResume {
            schedulePause(false)
        }
    }

    /// Map Engine status → Windows-style overlay phases + auto-release wait.
    func mirrorEngineStatusIfNeeded() {
        if applyModelDownloadFeedback() { return }
        let line = engine.statusLine.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !line.isEmpty else { return }
        // Idle launch pings Engine ("Engine starting…") — must not open the wait overlay.
        guard hasOpenMedia else {
            if subtitleWaitPhase.isActive { subtitleWaitPhase = .idle }
            isHoldingForSubtitles = false
            return
        }
        let lower = line.lowercased()

        // Progress UI finished for this open — no wait card; still recover MT like Win mid-job.
        if subtitleWaitReleased {
            if handleMtReadyStatus(lower: lower) {
                // handled
            } else if lower.contains("asr model ready") || lower.contains("asr_model_ready") {
                guard !consumedAsrReady else { return }
                consumedAsrReady = true
                autoModelDownloadStarted = false
                statusText = "识别模型已就绪 · 正在启动原文提取"
                Task { await restartAsrFromPlayhead() }
            } else if lower.hasPrefix("degraded") || (engine.degradedReason != nil && lower.contains("mt_")) {
                handleMtDegraded()
            } else if lower.hasPrefix("asr:") || lower.contains("vod_asr") || lower.hasPrefix("asr_window") {
                statusText = "正在生成原文字幕"
            } else if lower.hasPrefix("error") {
                statusText = line
            } else if lower.contains("need model") {
                let kind = (engine.lastEvent?.kind ?? "").lowercased()
                handleNeedModel(kind: kind.isEmpty ? "asr" : kind)
            }
            return
        }

        if lower.contains("need model") {
            let kind = (engine.lastEvent?.kind ?? "").lowercased()
            handleNeedModel(kind: kind.isEmpty ? "asr" : kind)
            return
        }

        if lower.contains("downloading llama") || lower.hasPrefix("downloading_mt_runtime")
            || lower.contains("downloading translategemma") || lower.hasPrefix("downloading_mt_gguf") {
            let detail = line
                .replacingOccurrences(of: "Downloading llama-server", with: "")
                .replacingOccurrences(of: "Downloading TranslateGemma", with: "")
                .replacingOccurrences(of: "downloading_mt_runtime", with: "")
                .replacingOccurrences(of: "downloading_mt_gguf", with: "")
                .trimmingCharacters(in: CharacterSet(charactersIn: ": "))
            holdPlaybackForBootstrap()
            beginSubtitleWait(.downloadingModel(detail: detail.isEmpty ? "翻译模型…" : detail))
            statusText = "正在下载翻译运行时" + (detail.isEmpty ? "" : " · \(detail)")
            return
        }

        if lower.contains("downloading asr") || lower.hasPrefix("downloading_asr_model") {
            let detail = line
                .replacingOccurrences(of: "Downloading ASR", with: "")
                .replacingOccurrences(of: "downloading_asr_model", with: "")
                .trimmingCharacters(in: CharacterSet(charactersIn: ": "))
            holdPlaybackForBootstrap()
            beginSubtitleWait(.downloadingModel(detail: detail.isEmpty ? "下载中…" : detail))
            statusText = "正在下载识别模型 whisper turbo（约 1.6 GB）" + (detail.isEmpty ? "" : " · \(detail)")
            return
        }

        if lower.contains("download_failed") || lower.contains("download failed") || lower.hasPrefix("error · download") {
            let msg = line.replacingOccurrences(of: "Error · ", with: "")
            beginSubtitleWait(.failed(message: msg.isEmpty ? "下载失败，请重试或检查网络" : msg))
            statusText = "下载运行库失败 · \(msg)"
            autoModelDownloadStarted = false
            autoMtDownloadStarted = false
            return
        }

        if lower.contains("asr model ready") || lower.contains("asr_model_ready") {
            guard !consumedAsrReady else { return }
            consumedAsrReady = true
            statusText = "识别模型已就绪 · 正在启动原文提取"
            autoModelDownloadStarted = false
            beginSubtitleWait(.startingAsr)
            Task { await restartAsrFromPlayhead() }
            return
        }

        if handleMtReadyStatus(lower: lower) {
            return
        }

        if lower.hasPrefix("degraded") || engine.degradedReason != nil && lower.contains("mt_") {
            handleMtDegraded()
            return
        }

        if lower.hasPrefix("error") {
            statusText = line
            if isHoldingForSubtitles {
                beginSubtitleWait(.failed(message: line))
            }
            return
        }

        // Only real ASR progress — do NOT match "Engine starting…" / "Opened · waiting…".
        if lower.hasPrefix("asr:") || lower.contains("vod_asr") || lower.hasPrefix("asr_window") {
            beginSubtitleWait(.generatingSource(detail: line))
            statusText = "正在生成原文字幕"
        }

        evaluateSubtitleWaitProgress()
    }

    func evaluateSubtitleWaitProgress() {
        guard !usingExistingSub else { return }
        guard !subtitleWaitReleased else { return }
        guard subtitleWaitPhase.isActive || isHoldingForSubtitles else { return }

        if case .failed = subtitleWaitPhase { return }
        if case .downloadingModel = subtitleWaitPhase { return }

        let src = engine.srcFrontier
        let zh = engine.zhFrontier

        // Win: waiting only when ShouldWaitForFirstZh; WaitForFirstZhBeforePlay sets coverage minutes.
        if settings.translateEnabled, !settings.playImmediatelyOnOpen,
           subtitleMode == .zh || subtitleMode == .dual {
            // Catch up to playhead on mid-file resume; cap at duration so we never wait past EOF.
            let minutesTarget = settings.waitForFirstZhBeforePlay
                ? max(0, settings.waitForZhMinutes) * 60
                : 0.05
            let baseTarget = minutesTarget > 0.5 ? minutesTarget : 0.05
            let pos = mpv.position
            var target = pos > 1.5 ? max(baseTarget, pos) : baseTarget
            if mpv.duration > 1 { target = min(target, mpv.duration) }
            waitTargetSeconds = target
            if let zh {
                let target = waitTargetSeconds
                beginSubtitleWait(.generatingZh(detail: "当前 \(format(zh)) / 目标 \(format(target))"))
                statusText = "等待译文至 \(format(target))… 影片已暂停"
                if zh + 0.05 >= target {
                    endSubtitleWait()
                    statusText = "译文已跟上 · 开始播放"
                }
            } else if src != nil {
                beginSubtitleWait(.generatingZh(detail: "当前译文 \(format(0)) · 等待首批"))
                statusText = "正在生成译文字幕"
            }
            return
        }

        if let src {
            let detail = "已生成到 \(format(src))"
            beginSubtitleWait(.generatingSource(detail: detail))
            statusText = "识别中 · \(subtitleMode.label) · 原文已到 \(format(src))"
            // playImmediatelyOnOpen (default): release on first source batch.
            if settings.playImmediatelyOnOpen || src > 0.3 {
                endSubtitleWait()
                statusText = "字幕已跟上 · 开始播放"
            }
        }
    }

    private func startSubtitlePolling(for path: String) {
        subtitlePollTask?.cancel()
        let gen = openGeneration
        subtitlePollTask = Task { [weak self] in
            for _ in 0..<40 {
                try? await Task.sleep(nanoseconds: 2_000_000_000)
                guard let self, !Task.isCancelled, self.openGeneration == gen else { return }
                if self.usingExistingSub { return }
                // Engine paths are authoritative. Stop rescanning the media folder.
                if self.engine.sourceSrtPath != nil || self.engine.zhSrtPath != nil {
                    self.evaluateSubtitleWaitProgress()
                    if self.subtitleWaitReleased { return }
                    continue
                }
                self.subPaths = SubtitleTrackResolver.refreshPreview(mediaPath: path, into: self.subPaths)
                let hasFile = SubtitleTrackResolver.file(for: self.subtitleMode, paths: self.subPaths) != nil
                if hasFile {
                    await self.applySubtitleMode()
                }
                self.mirrorEngineStatusIfNeeded()
                self.evaluateSubtitleWaitProgress()
            }
        }
    }

    private func startPositionPersistence() {
        positionPersistTask?.cancel()
        positionPersistTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 5_000_000_000)
                guard let self, !Task.isCancelled else { return }
                self.persistPositionIfNeeded()
            }
        }
    }

    private func persistPositionIfNeeded(clear: Bool = false) {
        guard settings.rememberPosition, let path = mpv.mediaPath else { return }
        if clear {
            PlaybackPositionStore.clear(path: path)
            return
        }
        PlaybackPositionStore.save(path: path, position: mpv.position, duration: mpv.duration)
    }

    private func format(_ seconds: Double) -> String {
        let s = Int(max(0, seconds).rounded(.down))
        return String(format: "%d:%02d", s / 60, s % 60)
    }
}
