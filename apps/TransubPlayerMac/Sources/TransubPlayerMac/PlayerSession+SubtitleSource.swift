import AppKit
import Foundation

extension PlayerSession {
    /// Win `ActiveSource` — Off when no media.
    var activeSubtitleSource: SubtitleSourceKind {
        guard hasMedia else { return .off }
        return settings.subtitleSourceKind
    }

    var isLocalSubtitleSource: Bool {
        activeSubtitleSource == .local
    }

    var hasLocalSubtitle: Bool {
        !cachedLocalSidecars.isEmpty
    }

    var localSidecars: [SidecarSubtitleDiscovery.Sidecar] {
        cachedLocalSidecars
    }

    /// Win `SelectSubtitleSourceAsync`.
    func selectSubtitleSource(_ kind: SubtitleSourceKind) async {
        guard hasMedia, let media = mpv.mediaPath else {
            statusText = "尚未打开影片"
            return
        }
        let previous = settings.subtitleSourceKind
        let wasPlaying = !mpv.paused
        settings.subtitleSourceKind = kind
        settings.save()
        bumpChrome()

        switch kind {
        case .off:
            await setSubtitleMode(.off)
            statusText = "字幕已关闭 · 不自动识别/翻译/在线查找"
        case .online:
            await findOnlineSubtitles(mediaPath: media)
        case .local:
            await useLocalSubtitle(mediaPath: media)
        case .live:
            await useLiveSubtitle(
                mediaPath: media,
                pauseForWait: previous != .live && wasPlaying
            )
        }
    }

    func selectLocalSidecar(_ subPath: String) async {
        guard hasMedia, let media = mpv.mediaPath else { return }
        guard FileManager.default.fileExists(atPath: subPath) else {
            statusText = "字幕文件不存在"
            return
        }
        if usingExistingSub, activeExternalSubPath == subPath {
            if subtitleMode == .off {
                await setSubtitleMode(settings.subtitleDisplayMode == .off ? .zh : settings.subtitleDisplayMode)
            }
            settings.subtitleSourceKind = .local
            settings.save()
            return
        }
        settings.subtitleSourceKind = .local
        settings.save()
        await loadExternalSubtitle(path: subPath, origin: .local, mediaPath: media)
        statusText = "使用现有字幕 · \(URL(fileURLWithPath: subPath).lastPathComponent)"
        bumpChrome()
    }

    /// Manual / Online source: open picker, download, apply.
    func findOnlineSubtitles(mediaPath: String) async {
        if onlineSubtitleBusy { return }
        onlineSubtitleBusy = true
        defer { onlineSubtitleBusy = false }

        statusText = "正在搜索在线字幕…"
        beginSubtitleWait(.checkingModels)
        let pick = await presentOnlineSubtitlePicker(mediaPath: mediaPath)
        hideSubtitleWaitCard()
        guard let pick else {
            statusText = "在线字幕 · 已跳过"
            if settings.subtitleSourceKind == .online {
                statusText = "在线字幕无匹配 · 不自动原文提取"
            }
            bumpChrome()
            return
        }

        do {
            statusText = "正在下载字幕…"
            let saved = try await OnlineSubtitleClient.downloadAndSave(pick: pick, mediaPath: mediaPath)
            try? await engine.cancel()
            usingExistingSub = true
            externalSubOrigin = .online
            activeExternalSubPath = saved
            refreshLocalSidecars(for: mediaPath)
            await mpv.setSubtitle(path: saved)
            if subtitleMode == .off {
                await setSubtitleMode(.zh)
            }
            settings.subtitleSourceKind = .online
            settings.save()
            statusText = "联网字幕已加载 · \(URL(fileURLWithPath: saved).lastPathComponent)"
            if mpv.paused, settings.autoPlayOnOpen {
                await mpv.setPaused(false)
            }
            bumpChrome()
        } catch {
            statusText = "联网字幕失败 · \(error.localizedDescription)"
            bumpChrome()
        }
    }

    func useLocalSubtitle(mediaPath: String) async {
        try? await engine.cancel()
        endSubtitleWait(resume: false)
        let local = SidecarSubtitleDiscovery.findPreferred(mediaPath: mediaPath)
        guard let local else {
            usingExistingSub = false
            externalSubOrigin = .none
            activeExternalSubPath = nil
            statusText = "仅本地字幕 · 同目录无成片 · 不自动原文提取"
            bumpChrome()
            return
        }
        await loadExternalSubtitle(path: local, origin: .local, mediaPath: mediaPath)
        statusText = "使用现有字幕 · \(URL(fileURLWithPath: local).lastPathComponent)"
        bumpChrome()
    }

    func useLiveSubtitle(mediaPath: String, pauseForWait: Bool) async {
        if pauseForWait, shouldArmWaitOnLiveSwitch() {
            if !mpv.paused {
                await mpv.setPaused(true)
            }
            if !isHoldingForSubtitles {
                isHoldingForSubtitles = true
                beginSubtitleWait(.startingAsr)
            }
        }

        let needStart = usingExistingSub
            || (engine.mediaPath == nil && engine.srcFrontier == nil)

        if subtitleMode == .off {
            await setSubtitleMode(.zh)
        }

        if !needStart {
            statusText = "实时字幕 · 已在运行"
            bumpChrome()
            return
        }

        kickLivePreviewAfterExternal(mediaPath: mediaPath)
    }

    func loadExternalSubtitle(path: String, origin: ExternalSubOrigin, mediaPath: String) async {
        try? await engine.cancel()
        hideSubtitleWaitCard()
        subtitleWaitReleased = true
        usingExistingSub = true
        externalSubOrigin = origin
        activeExternalSubPath = path
        await mpv.setSubtitle(path: path)
        if subtitleMode == .off {
            await setSubtitleMode(.zh)
        }
    }

    func kickLivePreviewAfterExternal(mediaPath: String) {
        let fromExternal = usingExistingSub
        let pos = mpv.position
        // Sidecars must not count as "ASR cache" — Live switch always starts the engine.
        let hasAsrCache = SubtitleTrackResolver.hasReadyAsrPreview(mediaPath: mediaPath)

        usingExistingSub = false
        externalSubOrigin = .none
        activeExternalSubPath = nil
        settings.subtitleSourceKind = .live
        settings.save()

        let gen = openGeneration
        Task {
            guard openGeneration == gen else { return }
            await mpv.clearSubtitle()
            if hasAsrCache {
                subPaths = SubtitleTrackResolver.resolve(mediaPath: mediaPath)
                await applySubtitleMode()
            }
            guard openGeneration == gen else { return }
            if pos >= 15 {
                await restartAsrFromPlayhead()
            } else {
                await startLiveAsr(mediaPath: mediaPath, startFrom: nil)
            }
            guard openGeneration == gen else { return }
            statusText = fromExternal ? "已切换实时字幕 · 正在启动识别" : "正在启动实时字幕"
            bumpChrome()
        }
    }

    func startLiveAsr(mediaPath: String, startFrom: Double?) async {
        let gen = openGeneration
        let waitZh = shouldWaitForFirstZh()
        let autoPlay = settings.autoPlayOnOpen && !waitZh
        if waitZh {
            await mpv.setPaused(true)
            isHoldingForSubtitles = true
            beginSubtitleWait(.connectingEngine)
        } else {
            endSubtitleWait(resume: autoPlay)
        }

        do {
            try await engine.configure(
                dataRoot: SubtitleTrackResolver.defaultDataRoot().path,
                llmBaseUrl: engine.llmBaseUrl ?? ManagedMt.v1Url,
                managedMt: true,
                translateModelId: settings.translateModelId
            )
            guard openGeneration == gen else { return }
            let knownDuration = mpv.duration > 1 ? mpv.duration : nil
            try await engine.open(
                media: mediaPath,
                translate: settings.translateEnabled,
                src: settings.sourceLang,
                tgt: settings.translateTarget,
                startFrom: startFrom,
                duration: knownDuration,
                llmBaseUrl: engine.llmBaseUrl ?? ManagedMt.v1Url,
                managedMt: true,
                translateModelId: settings.translateModelId
            )
            guard openGeneration == gen else { return }
            subPaths = SubtitleTrackResolver.resolve(mediaPath: mediaPath)
            await applySubtitleMode()
            if waitZh, !subtitleWaitReleased {
                beginSubtitleWait(.startingAsr)
                mirrorEngineStatusIfNeeded()
                evaluateSubtitleWaitProgress()
            }
        } catch {
            guard openGeneration == gen else { return }
            statusText = "实时字幕 · \(error.localizedDescription)"
            if waitZh, !subtitleWaitReleased {
                beginSubtitleWait(.failed(message: error.localizedDescription))
            }
        }
    }

    func shouldArmWaitOnLiveSwitch() -> Bool {
        settings.waitForFirstZhBeforePlay
            && settings.translateEnabled
            && (subtitleMode == .zh || subtitleMode == .dual)
            && settings.sourceLang != "en"
    }

    /// Awaitable online picker (sheet).
    func presentOnlineSubtitlePicker(mediaPath: String) async -> OnlineSubtitleResult? {
        await withCheckedContinuation { (cont: CheckedContinuation<OnlineSubtitleResult?, Never>) in
            if let old = onlinePickContinuation {
                old.resume(returning: nil)
            }
            onlinePickContinuation = cont
            onlinePickerMediaPath = mediaPath
            showOnlineSubtitlePicker = true
        }
    }

    func completeOnlineSubtitlePicker(_ result: OnlineSubtitleResult?) {
        showOnlineSubtitlePicker = false
        onlinePickerMediaPath = nil
        let cont = onlinePickContinuation
        onlinePickContinuation = nil
        cont?.resume(returning: result)
    }
}
