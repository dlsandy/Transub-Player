import AppKit
import Combine
import Foundation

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
    @Published var openUrlText = ""
    @Published var isFullscreen = false
    /// Windows Opening / WaitZh overlay phase.
    @Published private(set) var subtitleWaitPhase: SubtitleWaitPhase = .idle
    /// True while we hold playback for bootstrap / wait-for-zh (Space skips).
    @Published private(set) var isHoldingForSubtitles = false

    private var subPaths = SubtitleTrackResolver.Paths()
    private var hideChromeTask: Task<Void, Never>?
    private var recordPath: String?
    private var subtitlePollTask: Task<Void, Never>?
    private var positionPersistTask: Task<Void, Never>?
    private var openInFlight = false
    private var cancellables = Set<AnyCancellable>()
    private var autoModelDownloadStarted = false
    private var waitTargetSeconds: Double = 0

    init() {
        // Nested stores must invalidate Commands / menus when their @Published change.
        for child in [mpv.objectWillChange, playlist.objectWillChange, favorites.objectWillChange, recent.objectWillChange, lan.objectWillChange, engine.objectWillChange] as [ObservableObjectPublisher] {
            child
                .receive(on: RunLoop.main)
                .sink { [weak self] _ in self?.objectWillChange.send() }
                .store(in: &cancellables)
        }
        engine.onSubtitleArtifact = { [weak self] _ in
            Task { @MainActor in
                await self?.refreshSubtitlesFromDisk()
            }
        }
        engine.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                self?.mirrorEngineStatusIfNeeded()
            }
            .store(in: &cancellables)
        mpv.onEof = { [weak self] in
            Task { @MainActor in
                self?.persistPositionIfNeeded(clear: true)
                self?.statusText = "End of media"
                await self?.playNextIfAny()
            }
        }
        Task { await mpv.setVolume(settings.volume) }
        applyAlwaysOnTop()
    }

    func onGLReady(_ view: MpvOpenGLView) {
        mpv.attachGLView(view)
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
        if openInFlight { return }
        openInFlight = true
        defer { openInFlight = false }

        showChrome()
        beginSubtitleWait(.opening)
        statusText = "正在打开视频…"
        persistPositionIfNeeded()

        if !mpv.glReady {
            for _ in 0..<50 {
                try? await Task.sleep(nanoseconds: 40_000_000)
                if mpv.glReady { break }
            }
        }
        guard mpv.glReady else {
            statusText = MpvError.viewNotReady.localizedDescription
            endSubtitleWait()
            return
        }

        do {
            if !mpv.isRunning {
                try await mpv.start()
            }
            try await mpv.loadFile(path)
            await mpv.setVolume(settings.volume)
            await mpv.applyPicture(
                contrast: settings.contrast,
                brightness: settings.brightness,
                saturation: settings.saturation,
                enhance: settings.enhance
            )
            await mpv.applyLut(settings.lutPath.isEmpty ? nil : settings.lutPath)
            playlist.activate(path)
            recent.remember(path)
            subPaths = SubtitleTrackResolver.resolve(mediaPath: path)
            await applySubtitleMode()
            startSubtitlePolling(for: path)
            startPositionPersistence()

            // Duration must settle before Engine open — ASR uses it (and fall-back probe is fragile).
            let knownDuration = await mpv.waitForDuration(timeoutMs: 2500)

            if settings.rememberPosition, let resume = PlaybackPositionStore.position(for: path) {
                await mpv.seek(to: resume)
                statusText = "续播 · \(URL(fileURLWithPath: path).lastPathComponent)"
            } else {
                statusText = "已打开 · \(URL(fileURLWithPath: path).lastPathComponent)"
            }

            let shouldHold = shouldHoldPlaybackForSubtitles
            if shouldHold {
                if !mpv.paused { await mpv.togglePause() }
                isHoldingForSubtitles = true
            } else if settings.playImmediatelyOnOpen, mpv.paused {
                await mpv.togglePause()
                isHoldingForSubtitles = false
            }

            bumpChrome()
            beginSubtitleWait(.connectingEngine)

            do {
                try await engine.configure(
                    dataRoot: SubtitleTrackResolver.defaultDataRoot().path,
                    llmBaseUrl: settings.llmBaseUrl
                )
                beginSubtitleWait(.checkingModels)
                try await engine.open(
                    media: path,
                    translate: settings.translateEnabled,
                    src: settings.sourceLang,
                    tgt: settings.translateTarget,
                    duration: knownDuration > 1 ? knownDuration : nil,
                    llmBaseUrl: settings.llmBaseUrl
                )
                beginSubtitleWait(.startingAsr)
                mirrorEngineStatusIfNeeded()
                evaluateSubtitleWaitProgress()
            } catch {
                statusText = "播放中 · 引擎: \(error.localizedDescription)"
                engine.reportFailure(error.localizedDescription)
                beginSubtitleWait(.failed(message: error.localizedDescription))
            }
        } catch {
            statusText = error.localizedDescription
            engine.reportFailure(error.localizedDescription)
            beginSubtitleWait(.failed(message: error.localizedDescription))
            return
        }
    }

    private var shouldHoldPlaybackForSubtitles: Bool {
        if settings.waitForFirstZhBeforePlay && settings.translateEnabled {
            return true
        }
        // Always hold briefly during bootstrap card; skip releases.
        return !settings.playImmediatelyOnOpen
    }

    func openMany(_ paths: [String]) async {
        guard let first = paths.first else { return }
        playlist.replace(paths)
        await open(path: first)
    }

    func playNextIfAny() async {
        if let next = playlist.next() {
            await open(path: next)
        }
    }

    func playPreviousIfAny() async {
        if let prev = playlist.previous() {
            await open(path: prev)
        }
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
        let wasHolding = isHoldingForSubtitles
        isHoldingForSubtitles = false
        subtitleWaitPhase = .idle
        statusText = "已跳过等待，开始播放"
        if wasHolding, mpv.paused {
            Task { await mpv.togglePause() }
        }
        bumpChrome()
    }

    func retryRuntimeDownload() async {
        autoModelDownloadStarted = false
        beginSubtitleWait(.downloadingModel(detail: "准备下载…"))
        await downloadAsrModel()
    }

    func stopPlayback() async {
        persistPositionIfNeeded()
        await mpv.stopPlayback()
        statusText = "Stopped"
        showChrome()
    }

    func userSeek(to seconds: Double) async {
        await mpv.seek(to: seconds)
        try? await engine.seek(position: seconds)
        bumpChrome()
    }

    func seekRelative(_ delta: Double) async {
        await mpv.seekRelative(delta)
        try? await engine.seek(position: mpv.position)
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
        await mpv.applyPicture(
            contrast: settings.contrast,
            brightness: settings.brightness,
            saturation: settings.saturation,
            enhance: settings.enhance
        )
        statusText = settings.enhance ? "画质增强 · 开" : "画质增强 · 关"
        bumpChrome()
    }

    func takeScreenshot() async {
        if let path = await mpv.takeScreenshot() {
            statusText = "截图已保存 · \(URL(fileURLWithPath: path).lastPathComponent)"
        } else {
            statusText = "截图失败"
        }
        bumpChrome()
    }

    func toggleFullscreen() {
        PlayerFullscreen.toggle()
        // styleMask updates asynchronously
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { [weak self] in
            self?.isFullscreen = PlayerFullscreen.isFullscreen
            self?.showChrome()
        }
    }

    func applyAlwaysOnTop() {
        guard let window = NSApp.keyWindow ?? NSApp.windows.first else { return }
        window.level = settings.alwaysOnTop ? .floating : .normal
    }

    func restartAsrFromPlayhead() async {
        let dur = mpv.duration > 1 ? mpv.duration : nil
        try? await engine.restartFromPlayhead(position: mpv.position, settings: settings, duration: dur)
        statusText = "ASR restart · \(format(mpv.position))"
    }

    func setSubtitleMode(_ mode: SubtitleDisplayMode) async {
        subtitleMode = mode
        await applySubtitleMode()
        statusText = "Subtitle · \(mode.label)"
        bumpChrome()
    }

    func downloadAsrModel() async {
        do {
            try await engine.downloadAsrModel()
            statusText = "Downloading Whisper turbo…"
        } catch {
            statusText = error.localizedDescription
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
            lan.start(sharing: path)
            statusText = lan.urlText.isEmpty ? "LAN share starting…" : "LAN · \(lan.urlText)"
        }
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
        try? await engine.configure(llmBaseUrl: settings.llmBaseUrl)
        await mpv.setVolume(settings.volume)
        await mpv.applyPicture(
            contrast: settings.contrast,
            brightness: settings.brightness,
            saturation: settings.saturation,
            enhance: settings.enhance
        )
        await mpv.applyLut(settings.lutPath.isEmpty ? nil : settings.lutPath)
        statusText = "Settings applied"
    }

    func shutdown() async {
        persistPositionIfNeeded()
        hideChromeTask?.cancel()
        subtitlePollTask?.cancel()
        positionPersistTask?.cancel()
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
        chromeVisible = true
        hideChromeTask?.cancel()
        guard NSApp.isActive else {
            hideChromeTask = nil
            return
        }
        hideChromeTask = Task {
            try? await Task.sleep(nanoseconds: 2_800_000_000)
            guard !Task.isCancelled else { return }
            guard NSApp.isActive else { return }
            if mpv.isRunning && !mpv.paused {
                chromeVisible = false
            }
        }
    }

    private func applySubtitleMode() async {
        // Prefer Engine protocol `path` over re-hashing preview dirs (Core PreviewLayout).
        let paths = SubtitleTrackResolver.mergeEngineArtifacts(
            into: subPaths,
            source: engine.sourceSrtPath,
            translated: engine.zhSrtPath,
            dual: engine.dualSrtPath
        )
        let file = SubtitleTrackResolver.file(for: subtitleMode, paths: paths)
        await mpv.setSubtitle(path: file)
        if subtitleMode != .off && file == nil {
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

    private func refreshSubtitlesFromDisk() async {
        guard let media = engine.mediaPath ?? mpv.mediaPath else { return }
        subPaths = SubtitleTrackResolver.resolve(mediaPath: media)
        await applySubtitleMode()
    }

    private func beginSubtitleWait(_ phase: SubtitleWaitPhase) {
        subtitleWaitPhase = phase
        if phase.isActive {
            showChrome()
        }
    }

    private func holdPlaybackForBootstrap() {
        isHoldingForSubtitles = true
        if !mpv.paused {
            Task { await mpv.togglePause() }
        }
    }

    private func endSubtitleWait() {
        subtitleWaitPhase = .idle
        if isHoldingForSubtitles {
            isHoldingForSubtitles = false
            if mpv.paused {
                Task { await mpv.togglePause() }
            }
        }
    }

    /// Map Engine status → Windows-style overlay phases + auto-release wait.
    private func mirrorEngineStatusIfNeeded() {
        let line = engine.statusLine.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !line.isEmpty else { return }
        let lower = line.lowercased()

        if lower.contains("need model") {
            statusText = "未找到识别模型 · 正在下载 whisper turbo（约 1.6 GB）"
            holdPlaybackForBootstrap()
            beginSubtitleWait(.downloadingModel(detail: "连接镜像…"))
            if !autoModelDownloadStarted {
                autoModelDownloadStarted = true
                Task { await downloadAsrModel() }
            }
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
            return
        }

        if lower.contains("asr model ready") || lower.contains("asr_model_ready") {
            statusText = "识别模型已就绪 · 正在启动原文提取"
            autoModelDownloadStarted = false
            beginSubtitleWait(.startingAsr)
            Task { await restartAsrFromPlayhead() }
            return
        }

        if lower.hasPrefix("degraded") {
            statusText = "暂显原文 · 翻译组件未就绪"
            // MT missing: don't block forever on wait-for-zh.
            if settings.waitForFirstZhBeforePlay, engine.srcFrontier != nil {
                endSubtitleWait()
            }
            return
        }

        if lower.hasPrefix("error") {
            statusText = line
            if isHoldingForSubtitles {
                beginSubtitleWait(.failed(message: line))
            }
            return
        }

        if lower.hasPrefix("asr:") || lower.contains("vod_asr") || lower.contains("starting") {
            beginSubtitleWait(.generatingSource(detail: line))
            statusText = "正在生成原文字幕"
        }

        evaluateSubtitleWaitProgress()
    }

    private func evaluateSubtitleWaitProgress() {
        guard subtitleWaitPhase.isActive || isHoldingForSubtitles else { return }

        if case .failed = subtitleWaitPhase { return }
        if case .downloadingModel = subtitleWaitPhase { return }

        let src = engine.srcFrontier
        let zh = engine.zhFrontier

        if let src {
            let detail = "已生成到 \(format(src))"
            if settings.translateEnabled, settings.waitForFirstZhBeforePlay {
                waitTargetSeconds = max(0, settings.waitForZhMinutes) * 60
                if let zh {
                    let target = waitTargetSeconds > 0.5 ? waitTargetSeconds : 0.1
                    beginSubtitleWait(.generatingZh(detail: "当前 \(format(zh)) / 目标 \(format(target))"))
                    statusText = "等待译文至 \(format(target))… 影片已暂停"
                    if zh + 0.2 >= target {
                        endSubtitleWait()
                        statusText = "译文已跟上 · 开始播放"
                    }
                } else {
                    beginSubtitleWait(.generatingZh(detail: "当前译文 \(format(0)) · 等待首批"))
                    statusText = "正在生成译文字幕"
                }
            } else {
                beginSubtitleWait(.generatingSource(detail: detail))
                statusText = "识别中 · \(subtitleMode.label) · 原文已到 \(format(src))"
                // Default watch_along: dismiss overlay once first source cue exists.
                if settings.playImmediatelyOnOpen || !isHoldingForSubtitles {
                    if !isHoldingForSubtitles {
                        subtitleWaitPhase = .idle
                    } else if src > 0.3 {
                        endSubtitleWait()
                    }
                } else if src > 0.3 {
                    endSubtitleWait()
                }
            }
        }
    }

    private func startSubtitlePolling(for path: String) {
        subtitlePollTask?.cancel()
        subtitlePollTask = Task {
            for _ in 0..<180 {
                try? await Task.sleep(nanoseconds: 1_500_000_000)
                guard !Task.isCancelled else { return }
                subPaths = SubtitleTrackResolver.resolve(mediaPath: path)
                let hasFile = SubtitleTrackResolver.file(for: subtitleMode, paths: subPaths) != nil
                    || engine.sourceSrtPath != nil
                    || engine.zhSrtPath != nil
                if hasFile {
                    await applySubtitleMode()
                }
                mirrorEngineStatusIfNeeded()
                evaluateSubtitleWaitProgress()
            }
        }
    }

    private func startPositionPersistence() {
        positionPersistTask?.cancel()
        positionPersistTask = Task {
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 5_000_000_000)
                guard !Task.isCancelled else { return }
                persistPositionIfNeeded()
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
