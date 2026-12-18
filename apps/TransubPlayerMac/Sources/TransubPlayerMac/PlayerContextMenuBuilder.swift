import AppKit
import Foundation

/// Builds the player right-click menu to match Windows `PlayerContextMenu` order/labels.
/// Missing Win-only features (export / clip / online subs / Transub handoff) are omitted.
@MainActor
enum PlayerContextMenuBuilder {
    static func makeMenu(
        session: PlayerSession,
        mpv: MpvPlayer,
        retain: (MenuActionProxy) -> Void
    ) -> NSMenu {
        let menu = NSMenu()
        let has = session.hasMedia

        // —— Open ——
        add(menu, retain, title: "打开文件…", key: "o", modifiers: .command) {
            NotificationCenter.default.post(name: .transubOpenMedia, object: nil)
        }
        add(menu, retain, title: "打开流媒体地址…", key: "o", modifiers: [.command, .shift]) {
            session.showOpenUrl = true
        }
        menu.addItem(.separator())

        // —— Playback chrome ——
        add(menu, retain, title: "播放 / 暂停", enabled: session.canTogglePause, key: " ") {
            Task { await session.togglePause() }
        }
        add(menu, retain, title: "停止", enabled: session.canStop) {
            Task { await session.stopPlayback() }
        }
        add(
            menu, retain,
            title: "静音",
            enabled: session.canMute,
            state: mpv.muted ? .on : .off,
            key: "m"
        ) {
            Task { await session.toggleMute() }
        }
        add(menu, retain, title: "视频全屏", enabled: has, key: "f") {
            session.toggleFullscreen()
        }
        add(
            menu, retain,
            title: "置顶",
            state: session.settings.alwaysOnTop ? .on : .off,
            key: "t"
        ) {
            session.toggleAlwaysOnTop()
        }
        menu.addItem(.separator())

        // —— Subtitle source (Win SubSource) ——
        let sourceKind = session.settings.subtitleSourceKind
        addSubmenu(menu, title: "字幕来源：\(sourceKind.label)", enabled: has) { sub in
            for kind in SubtitleSourceKind.allCases {
                var title = kind.label
                if kind == .local, !session.hasLocalSubtitle {
                    title = "本地字幕 (无)"
                }
                if kind == sourceKind { title += " ✓" }
                add(sub, retain, title: title, enabled: has) {
                    Task { await session.selectSubtitleSource(kind) }
                }
            }
            if session.localSidecars.count > 1 {
                sub.addItem(.separator())
                for side in session.localSidecars {
                    let label = side.tag.isEmpty
                        ? "本地 · \(side.ext.uppercased())"
                        : "本地 · \(side.tag)"
                    let mark = (session.usingExistingSub && session.activeExternalSubPath == side.path) ? " ✓" : ""
                    add(sub, retain, title: label + mark, enabled: has) {
                        Task { await session.selectLocalSidecar(side.path) }
                    }
                }
            }
        }

        // —— Subtitles layout ——
        addSubmenu(menu, title: "字幕显示", enabled: has && !session.isLocalSubtitleSource) { sub in
            add(sub, retain, title: "译文", enabled: session.canChangeSubtitleMode, key: "1") {
                Task { await session.setSubtitleMode(.zh) }
            }
            add(sub, retain, title: "原文", enabled: session.canChangeSubtitleMode, key: "2") {
                Task { await session.setSubtitleMode(.source) }
            }
            add(sub, retain, title: "双语", enabled: session.canChangeSubtitleMode, key: "3") {
                Task { await session.setSubtitleMode(.dual) }
            }
            sub.addItem(.separator())
            add(sub, retain, title: "显示 / 隐藏字幕", enabled: has, key: "v") {
                Task { await session.toggleSubtitlesVisible() }
            }
            sub.addItem(.separator())
            add(sub, retain, title: "字幕延后 0.5 秒", enabled: has, key: "z") {
                Task { await session.adjustSubDelay(0.5) }
            }
            add(sub, retain, title: "字幕提前 0.5 秒", enabled: has, key: "x") {
                Task { await session.adjustSubDelay(-0.5) }
            }
            sub.addItem(.separator())
            add(sub, retain, title: "从当前位置重新识别", enabled: session.canRestartAsr) {
                Task { await session.restartAsrFromPlayhead() }
            }
        }

        // —— Source language ——
        let src = LanguageOptions.normalizeSource(session.settings.sourceLang)
        let srcLabel = LanguageOptions.sourceOption(for: src).fullLabel
        addSubmenu(menu, title: "片源：\(srcLabel)", enabled: has) { sub in
            for opt in LanguageOptions.sources {
                add(
                    sub, retain,
                    title: opt.fullLabel,
                    state: opt.code == src ? .on : .off
                ) {
                    Task { await session.setSourceLanguage(opt.code) }
                }
            }
        }

        // —— ASR model (Mac: turbo only) ——
        let asrReady = ManagedAsrModels.isTurboInstalled()
        addSubmenu(menu, title: "识别：Whisper turbo", enabled: true) { sub in
            add(
                sub, retain,
                title: asrReady ? "ggml-large-v3-turbo" : "下载 Whisper turbo…",
                enabled: true,
                state: asrReady ? .on : .off
            ) {
                if !asrReady {
                    Task { await session.downloadAsrModel() }
                }
            }
        }

        // —— Translate model ——
        let mtId = ManagedMtModels.normalize(session.settings.translateModelId)
        let mtLabel = ManagedMtModels.spec(for: mtId).label
        addSubmenu(menu, title: "翻译：\(mtLabel)", enabled: true) { sub in
            for spec in ManagedMtModels.selectable {
                let ready = ManagedMtModels.isReady(spec.id)
                add(
                    sub, retain,
                    title: ready ? spec.label : "\(spec.label)（未安装）",
                    state: spec.id == mtId ? .on : .off
                ) {
                    Task { await session.setTranslateModelId(spec.id) }
                }
            }
        }

        // —— Speed ——
        addSubmenu(menu, title: "倍速", enabled: session.canChangeSpeed) { sub in
            for s in MpvPlayer.contextMenuSpeedSteps {
                add(
                    sub, retain,
                    title: speedLabel(s),
                    enabled: session.canChangeSpeed,
                    state: abs(mpv.speed - s) < 0.01 ? .on : .off
                ) {
                    Task { await mpv.setSpeed(s) }
                }
            }
            sub.addItem(.separator())
            add(sub, retain, title: "循环倍速", enabled: session.canChangeSpeed, key: "[") {
                Task { await session.cycleSpeed(forward: true) }
            }
            add(sub, retain, title: "重置倍速", enabled: session.canChangeSpeed, key: "]") {
                Task { await mpv.setSpeed(1.0) }
            }
        }

        // —— Color grade / scene tone + LUT ——
        addSubmenu(menu, title: colorGradeHeader(session: session, mpv: mpv), enabled: has) { sub in
            add(
                sub, retain,
                title: session.settings.sceneToneEnabled ? "关闭场景影调" : "开启场景影调",
                enabled: has
            ) {
                Task { await session.toggleSceneTone() }
            }
            sub.addItem(.separator())
            for pref in SceneTonePreference.allCases {
                let on = session.settings.sceneTonePref == pref && session.settings.sceneToneEnabled
                add(sub, retain, title: pref.label, enabled: has, state: on ? .on : .off) {
                    Task { await session.setSceneTonePreference(pref) }
                }
            }
            sub.addItem(.separator())
            for level in SceneToneIntensity.allCases {
                let on = session.settings.sceneToneIntensityValue == level
                add(
                    sub, retain,
                    title: "强度 · \(level.label)",
                    enabled: has && session.settings.sceneToneEnabled,
                    state: on ? .on : .off
                ) {
                    Task { await session.setSceneToneIntensity(level) }
                }
            }
            sub.addItem(.separator())
            add(
                sub, retain,
                title: session.sceneToneComparing ? "结束对比" : "对比原片",
                enabled: has
            ) {
                Task {
                    if session.sceneToneComparing {
                        await session.endSceneToneCompare()
                    } else {
                        await session.beginSceneToneCompare()
                    }
                }
            }
            sub.addItem(.separator())
            add(
                sub, retain,
                title: "重置影调",
                enabled: has && !session.settings.colorGrade.isDefault
            ) {
                Task { await session.resetColorGrade() }
            }
            sub.addItem(.separator())
            let activeLut: String? = {
                if let path = mpv.currentLutPath, !path.isEmpty { return path }
                let stored = session.settings.lutPath
                return stored.isEmpty ? nil : stored
            }()
            add(
                sub, retain,
                title: "LUT 关闭",
                enabled: has,
                state: activeLut == nil ? .on : .off
            ) {
                Task { await session.clearLut() }
            }
            LutPresets.ensureInstalled()
            for preset in LutPresets.catalog {
                let path = LutPresets.path(forId: preset.id)
                let on = path.map { samePath($0, activeLut) } ?? false
                add(sub, retain, title: preset.label, enabled: has, state: on ? .on : .off) {
                    Task { await session.applyLutPreset(id: preset.id) }
                }
            }
            sub.addItem(.separator())
            add(sub, retain, title: "打开 LUT 文件夹") {
                session.openLutsFolder()
            }
        }

        // —— Video enhance (Mac: off / on; Win also has Light) ——
        let enhanceHeader = session.settings.enhance ? "画质：增强" : "画质：关闭"
        addSubmenu(menu, title: enhanceHeader, enabled: has) { sub in
            add(
                sub, retain,
                title: "关闭",
                enabled: has,
                state: session.settings.enhance ? .off : .on
            ) {
                Task { await session.setEnhanceEnabled(false) }
            }
            add(
                sub, retain,
                title: "增强",
                enabled: has,
                state: session.settings.enhance ? .on : .off
            ) {
                Task { await session.setEnhanceEnabled(true) }
            }
        }

        menu.addItem(.separator())

        // —— Capture ——
        add(menu, retain, title: "截图", enabled: session.canScreenshot, key: "s") {
            Task { await session.takeScreenshot() }
        }
        add(
            menu, retain,
            title: session.isRecording ? "停止录制" : "录制直播…",
            enabled: session.canRecord,
            key: "r",
            modifiers: [.command, .shift]
        ) {
            Task { await session.toggleRecording() }
        }

        addSubmenu(menu, title: "打开文件夹") { sub in
            add(sub, retain, title: "打开截图文件夹") {
                session.openScreenshotFolder()
            }
            add(sub, retain, title: "打开视频所在文件夹", enabled: has) {
                session.openMediaFolder()
            }
            add(sub, retain, title: "打开录制文件夹") {
                session.openRecordingsFolder()
            }
        }

        add(menu, retain, title: "显示 / 隐藏列表", key: "l") {
            session.togglePlaylistPanel()
        }

        menu.addItem(.separator())

        add(menu, retain, title: "用 Transub 生成高质量字幕…") {
            session.openTransubSite()
        }
        add(menu, retain, title: "设置…") {
            session.showSettings = true
        }

        return menu
    }

    // MARK: - Helpers

    private static func colorGradeHeader(session: PlayerSession, mpv: MpvPlayer) -> String {
        if session.settings.sceneToneEnabled {
            return "影调：\(session.settings.sceneTonePref.label)"
        }
        if let lut = mpv.currentLutPath ?? (session.settings.lutPath.isEmpty ? nil : session.settings.lutPath),
           let id = LutPresets.catalog.first(where: { LutPresets.path(forId: $0.id) == lut })?.label {
            return "影调：\(id)"
        }
        if !session.settings.colorGrade.isDefault {
            return "影调：手动"
        }
        return "影调"
    }

    private static func speedLabel(_ s: Double) -> String {
        if abs(s - 0.5) < 0.001 { return "0.5x" }
        if abs(s - 0.75) < 0.001 { return "0.75x" }
        if abs(s - 1.0) < 0.001 { return "1.0x" }
        if abs(s - 1.25) < 0.001 { return "1.25x" }
        if abs(s - 1.5) < 0.001 { return "1.5x" }
        if abs(s - 2.0) < 0.001 { return "2.0x" }
        return String(format: "%.2gx", s)
    }

    private static func samePath(_ a: String?, _ b: String?) -> Bool {
        guard let a, let b, !a.isEmpty, !b.isEmpty else { return false }
        return (a as NSString).standardizingPath == (b as NSString).standardizingPath
    }

    private static func addSubmenu(
        _ menu: NSMenu,
        title: String,
        enabled: Bool = true,
        build: (NSMenu) -> Void
    ) {
        let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
        item.isEnabled = enabled
        let sub = NSMenu(title: title)
        build(sub)
        item.submenu = sub
        menu.addItem(item)
    }

    private static func add(
        _ menu: NSMenu,
        _ retain: (MenuActionProxy) -> Void,
        title: String,
        enabled: Bool = true,
        state: NSControl.StateValue = .off,
        key: String = "",
        modifiers: NSEvent.ModifierFlags = [],
        action: @escaping () -> Void
    ) {
        let proxy = MenuActionProxy(action)
        retain(proxy)
        let item = NSMenuItem(
            title: title,
            action: #selector(MenuActionProxy.invoke),
            keyEquivalent: key
        )
        item.target = proxy
        item.isEnabled = enabled
        item.state = state
        if !key.isEmpty {
            item.keyEquivalentModifierMask = modifiers
        }
        menu.addItem(item)
    }
}

final class MenuActionProxy: NSObject {
    private let action: () -> Void

    init(_ action: @escaping () -> Void) {
        self.action = action
    }

    @objc func invoke() {
        action()
    }
}
