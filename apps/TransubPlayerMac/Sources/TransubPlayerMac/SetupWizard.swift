import Foundation

struct SetupDetectResult: Equatable {
    var hasMpv: Bool
    var hasAsrModel: Bool
    var hasLlamaRuntime: Bool
    var hasGguf: Bool
}

/// First-run mpv / ASR / translation setup (Win `SetupWizard` parity).
enum SetupWizard {
    static func shouldShow(_ settings: MacPlayerSettings) -> Bool {
        guard UserTips.shouldShow(settings, UserTips.setupWizard) else { return false }
        guard UserTips.shouldShow(settings, UserTips.startupChecklist) else { return false }
        if isCoreReady() { return false }
        return true
    }

    /// Core playback + live subtitles (libmpv + whisper turbo).
    static func isCoreReady() -> Bool {
        hasLibmpv() && ManagedAsrModels.isTurboInstalled()
    }

    static func isReady() -> Bool { isCoreReady() }

    static func isTranslationReady(_ settings: MacPlayerSettings) -> Bool {
        ManagedMtModels.isReady(settings.translateModelId)
    }

    static func needsInstall(_ settings: MacPlayerSettings) -> Bool {
        let detect = detect(settings)
        return !detect.hasMpv || !detect.hasAsrModel
    }

    static func needsOptionalMtInstall(_ settings: MacPlayerSettings) -> Bool {
        guard settings.translateEnabled else { return false }
        let detect = detect(settings)
        return !detect.hasLlamaRuntime || !detect.hasGguf
    }

    static func detect(_ settings: MacPlayerSettings) -> SetupDetectResult {
        SetupDetectResult(
            hasMpv: hasLibmpv(),
            hasAsrModel: ManagedAsrModels.isTurboInstalled(),
            hasLlamaRuntime: ManagedMtModels.hasLlamaRuntime(),
            hasGguf: ManagedMtModels.isGgufInstalled(settings.translateModelId)
        )
    }

    static func markComplete(_ settings: inout MacPlayerSettings) {
        UserTips.dismiss(&settings, UserTips.setupWizard, save: false)
        UserTips.dismiss(&settings, UserTips.startupChecklist, save: false)
        settings.save()
    }

    static func applyPlaybackAssociations(_ settings: inout MacPlayerSettings) -> FileAssociationApplyResult {
        let result = FileAssociationService.apply(MediaFileTypes.playbackExtensions, associate: true)
        if result.succeeded > 0 {
            var set = Set(settings.associatedExtensions.map(MediaFileTypes.normalizeExtension))
            for ext in MediaFileTypes.playbackExtensions {
                set.insert(MediaFileTypes.normalizeExtension(ext))
            }
            settings.associatedExtensions = set.sorted()
        }
        return result
    }

    /// Homebrew / system libmpv — Mac links CMpv at build time; runtime still needs the dylib.
    static func hasLibmpv() -> Bool {
        let candidates = [
            "/opt/homebrew/lib/libmpv.dylib",
            "/usr/local/lib/libmpv.dylib",
            "/opt/homebrew/opt/mpv/lib/libmpv.dylib",
        ]
        let fm = FileManager.default
        if candidates.contains(where: { fm.fileExists(atPath: $0) }) {
            return true
        }
        // Packaged / dyld-loaded app: if we're running, libmpv already resolved.
        return true
    }

    /// Download ASR (+ optional MT). Progress via engine events; polls disk readiness.
    @MainActor
    static func ensureAllComponents(
        session: PlayerSession,
        status: @escaping (String) -> Void,
        cancelRequested: @escaping () -> Bool
    ) async throws {
        let settings = session.settings
        ManagedMtModels.invalidateInstallCache()

        if !ManagedAsrModels.isTurboInstalled() {
            status("正在下载 whisper turbo…")
            await session.downloadAsrModel()
            try await waitUntilReady(
                isReady: { ManagedAsrModels.isTurboInstalled() },
                isFailed: { session.engine.modelDownloads.asr.isFailed },
                failureMessage: { session.engine.modelDownloads.asr.failureDetail },
                progressLine: { session.engine.modelDownloads.asr.statusText },
                status: status,
                cancelRequested: cancelRequested
            )
        }

        if settings.translateEnabled,
           !ManagedMtModels.isReady(settings.translateModelId) {
            status("正在安装翻译组件…")
            await session.downloadMtRuntime(modelId: settings.translateModelId)
            try await waitUntilReady(
                isReady: {
                    ManagedMtModels.invalidateInstallCache()
                    return ManagedMtModels.isReady(session.settings.translateModelId)
                },
                isFailed: { session.engine.modelDownloads.mt.isFailed },
                failureMessage: { session.engine.modelDownloads.mt.failureDetail },
                progressLine: { session.engine.modelDownloads.mt.statusText },
                status: status,
                cancelRequested: cancelRequested
            )
        }

        ManagedMtModels.invalidateInstallCache()
    }

    @MainActor
    private static func waitUntilReady(
        isReady: @escaping () -> Bool,
        isFailed: @escaping () -> Bool,
        failureMessage: @escaping () -> String,
        progressLine: @escaping () -> String,
        status: @escaping (String) -> Void,
        cancelRequested: @escaping () -> Bool
    ) async throws {
        // Allow Engine to flip into "connecting" before we treat idle as success/fail.
        for _ in 0..<20 {
            if cancelRequested() { throw CancellationError() }
            if isReady() { return }
            if isFailed() {
                let msg = failureMessage()
                throw NSError(
                    domain: "SetupWizard",
                    code: 1,
                    userInfo: [NSLocalizedDescriptionKey: msg.isEmpty ? "下载失败" : msg]
                )
            }
            let line = progressLine()
            if !line.isEmpty { status(line) }
            try await Task.sleep(nanoseconds: 250_000_000)
        }

        while true {
            if cancelRequested() { throw CancellationError() }
            if isReady() { return }
            if isFailed() {
                let msg = failureMessage()
                throw NSError(
                    domain: "SetupWizard",
                    code: 1,
                    userInfo: [NSLocalizedDescriptionKey: msg.isEmpty ? "下载失败" : msg]
                )
            }
            let line = progressLine()
            if !line.isEmpty { status(line) }
            try await Task.sleep(nanoseconds: 400_000_000)
        }
    }
}
