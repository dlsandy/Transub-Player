import SwiftUI

/// Bottom transport — Win-parity lean: prev/seek/play/next · mute/vol · speed · sub · util.
struct PlayerTransportBar: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @EnvironmentObject private var mpv: MpvPlayer
    var onOpen: () -> Void

    @State private var showVolume = false
    /// Playhead while dragging. Nil means follow the real playback position.
    @State private var scrubFraction: Double?

    var body: some View {
        VStack(spacing: 10) {
            scrubber

            HStack(alignment: .center, spacing: 10) {
                primaryControls
                Spacer(minLength: 6)
                // Keep subtitle / translation chips compact — borderless Menu otherwise
                // stretches across the Spacers and looks full-bleed.
                HStack(spacing: 8) {
                    subtitleSourceMenu
                    if session.hasLocalSubtitle, session.localSidecars.count > 1 {
                        localSidecarMenu
                    }
                    if showLanguageAndLayout {
                        languagePair
                        subtitleControls
                    }
                }
                .fixedSize(horizontal: true, vertical: false)
                .frame(height: ChromeIconButton.hitSize)
                Spacer(minLength: 6)
                utilityControls
            }
            .frame(height: ChromeIconButton.hitSize)
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 12)
        .background {
            Rectangle()
                .fill(.ultraThinMaterial)
                .overlay(CinemaTheme.surface.opacity(0.55))
                .ignoresSafeArea(edges: .bottom)
        }
    }

    private var scrubber: some View {
        HStack(spacing: 10) {
            Text(formatTime(shownPosition))
                .font(.system(size: 11, weight: .medium, design: .monospaced))
                .foregroundStyle(CinemaTheme.muted)
                .frame(width: 52, alignment: .leading)

            GeometryReader { geo in
                let ratio = scrubFraction ?? (mpv.duration > 0 ? min(1, max(0, mpv.position / mpv.duration)) : 0)
                let srcCov: CGFloat = {
                    guard let src = engine.srcFrontier, mpv.duration > 0 else { return 0 }
                    return CGFloat(min(1, max(0, src / mpv.duration)))
                }()
                let zhCov: CGFloat = {
                    guard let zh = engine.zhFrontier, mpv.duration > 0 else { return 0 }
                    return CGFloat(min(1, max(0, zh / mpv.duration)))
                }()
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(CinemaTheme.line.opacity(0.9))
                        .frame(height: 4)
                    // Source ASR coverage
                    Capsule()
                        .fill(CinemaTheme.success.opacity(0.4))
                        .frame(width: max(0, geo.size.width * srcCov), height: 4)
                    // Translated coverage
                    Capsule()
                        .fill(CinemaTheme.accent.opacity(0.35))
                        .frame(width: max(0, geo.size.width * zhCov), height: 4)
                    Capsule()
                        .fill(CinemaTheme.accent)
                        .frame(width: max(0, geo.size.width * ratio), height: 4)
                    Circle()
                        .fill(CinemaTheme.text)
                        .frame(width: 10, height: 10)
                        .offset(x: max(0, geo.size.width * ratio - 5))
                        .opacity(mpv.duration > 0 ? 1 : 0)
                }
                .frame(maxHeight: .infinity, alignment: .center)
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onChanged { value in
                            guard mpv.duration > 0, geo.size.width > 0 else { return }
                            let x = min(max(0, value.location.x), geo.size.width)
                            scrubFraction = Double(x / geo.size.width)
                            session.bumpChrome()
                        }
                        .onEnded { value in
                            defer { scrubFraction = nil }
                            guard mpv.duration > 0, geo.size.width > 0 else { return }
                            let x = min(max(0, value.location.x), geo.size.width)
                            let t = mpv.duration * Double(x / geo.size.width)
                            Task { await session.userSeek(to: t) }
                        }
                )
                .help("绿：原文覆盖 · 黄：译文覆盖")
            }
            .frame(height: 18)

            Text(formatTime(mpv.duration))
                .font(.system(size: 11, weight: .medium, design: .monospaced))
                .foregroundStyle(CinemaTheme.muted)
                .frame(width: 52, alignment: .trailing)
        }
    }

    private var primaryControls: some View {
        HStack(spacing: 4) {
            ChromeIconButton(systemName: "folder", help: "打开文件（⌘O）", action: onOpen)
            ChromeIconButton(
                systemName: "backward.end.fill",
                help: "上一项",
                disabled: !session.canPlayPrevious
            ) {
                Task { await session.playPreviousIfAny() }
            }
            ChromeIconButton(
                systemName: "gobackward.10",
                help: "后退 \(Int(session.settings.seekStep))s",
                disabled: !session.canSeek
            ) {
                Task { await session.seekRelative(-session.settings.seekStep) }
            }
            ChromeIconButton(
                systemName: mpv.paused || !mpv.isRunning ? "play.fill" : "pause.fill",
                help: mpv.paused ? "播放（空格）" : "暂停（空格）",
                role: .primary,
                disabled: !session.canTogglePause
            ) {
                Task { await session.togglePause() }
            }
            ChromeIconButton(
                systemName: "goforward.10",
                help: "前进 \(Int(session.settings.seekStep))s",
                disabled: !session.canSeek
            ) {
                Task { await session.seekRelative(session.settings.seekStep) }
            }
            ChromeIconButton(
                systemName: "forward.end.fill",
                help: "下一项",
                disabled: !session.canPlayNext
            ) {
                Task { await session.playNextIfAny() }
            }
            ChromeIconButton(
                systemName: "stop.fill",
                help: "停止",
                disabled: !session.canStop
            ) {
                Task { await session.stopPlayback() }
            }

            ChromeIconButton(
                systemName: mpv.muted || mpv.volume <= 0 ? "speaker.slash.fill" : volumeSymbol,
                help: "静音（M）",
                isOn: mpv.muted,
                disabled: !session.canMute
            ) {
                Task { await session.toggleMute() }
            }
            volumeButton

            ChromeIconButton(
                systemName: "gauge.with.dots.needle.33percent",
                help: "速度 \(String(format: "%.2gx", mpv.speed))（[ ]）",
                disabled: !session.canChangeSpeed
            ) {
                Task { await session.cycleSpeed(forward: true) }
            }
        }
    }

    private var volumeButton: some View {
        ChromeIconButton(
            systemName: "slider.horizontal.3",
            help: "音量",
            disabled: !session.canMute,
            action: { showVolume.toggle() }
        )
        .popover(isPresented: $showVolume, arrowEdge: .top) {
            VStack(alignment: .leading, spacing: 8) {
                Text("音量 \(mpv.volume)")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
                Slider(
                    value: Binding(
                        get: { Double(mpv.volume) },
                        set: { value in
                            let volume = Int(value)
                            session.settings.volume = volume
                            session.scheduleSettingsSave()
                            Task { await mpv.setVolume(volume) }
                        }
                    ),
                    in: 0...130
                )
                .frame(width: 160)
            }
            .padding(14)
        }
    }

    private var volumeSymbol: String {
        let v = mpv.volume
        if v <= 0 { return "speaker.slash.fill" }
        if v < 40 { return "speaker.wave.1.fill" }
        if v < 80 { return "speaker.wave.2.fill" }
        return "speaker.wave.3.fill"
    }

    /// Win: hide 预设/版式 when Local or Off.
    private var showLanguageAndLayout: Bool {
        let src = session.settings.subtitleSourceKind
        return src == .live || src == .online
    }

    /// Win SubSourceBox — 无字幕 / 联网 / 本地 / 实时.
    private var subtitleSourceMenu: some View {
        let selected = session.settings.subtitleSourceKind
        let hasLocal = session.hasLocalSubtitle
        return Menu {
            ForEach(SubtitleSourceKind.allCases) { kind in
                Button {
                    Task { await session.selectSubtitleSource(kind) }
                } label: {
                    let title: String = {
                        if kind == .local, !hasLocal { return "本地字幕 (无)" }
                        return kind.label
                    }()
                    if kind == selected {
                        Label(title, systemImage: "checkmark")
                    } else {
                        Text(title)
                    }
                }
            }
        } label: {
            HStack(spacing: 4) {
                Image(systemName: subtitleSourceSymbol(selected))
                    .font(.system(size: 12, weight: .semibold))
                Text(selected == .local && !hasLocal ? "本地(无)" : selected.label)
                    .font(.system(size: 11, weight: .semibold))
                    .lineLimit(1)
                Image(systemName: "chevron.up.chevron.down")
                    .font(.system(size: 8, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
            }
            .foregroundStyle(selected == .off ? CinemaTheme.muted : CinemaTheme.text)
            .padding(.horizontal, 8)
            .frame(height: ChromeIconButton.hitSize)
            .fixedSize(horizontal: true, vertical: false)
            .contentShape(Rectangle())
        }
        .menuStyle(.borderlessButton)
        .menuIndicator(.hidden)
        .disabled(!session.hasMedia)
        .help(selected.help)
        .fixedSize(horizontal: true, vertical: false)
        .background(CinemaTheme.surfaceRaised.opacity(0.7), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .stroke(CinemaTheme.line.opacity(0.9), lineWidth: 1)
        )
    }

    private func subtitleSourceSymbol(_ kind: SubtitleSourceKind) -> String {
        switch kind {
        case .off: return "captions.bubble"
        case .online: return "globe"
        case .local: return "doc.text"
        case .live: return "waveform"
        }
    }

    private var localSidecarMenu: some View {
        let sidecars = session.localSidecars
        let active = session.usingExistingSub ? session.activeExternalSubPath : nil
        return Menu {
            ForEach(sidecars, id: \.path) { side in
                Button {
                    Task { await session.selectLocalSidecar(side.path) }
                } label: {
                    let label = side.tag.isEmpty
                        ? "默认 · \(side.ext.uppercased())"
                        : "\(side.tag) · \(side.ext.uppercased())"
                    if side.path == active {
                        Label(label, systemImage: "checkmark")
                    } else {
                        Text(label)
                    }
                }
            }
        } label: {
            HStack(spacing: 3) {
                Image(systemName: "list.bullet.rectangle")
                    .font(.system(size: 11, weight: .semibold))
                Text("本地轨")
                    .font(.system(size: 11, weight: .semibold))
                Image(systemName: "chevron.up.chevron.down")
                    .font(.system(size: 8, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
            }
            .foregroundStyle(CinemaTheme.text)
            .padding(.horizontal, 8)
            .frame(height: ChromeIconButton.hitSize)
            .fixedSize(horizontal: true, vertical: false)
            .contentShape(Rectangle())
        }
        .menuStyle(.borderlessButton)
        .menuIndicator(.hidden)
        .help("切换同目录外挂字幕")
        .fixedSize(horizontal: true, vertical: false)
        .background(CinemaTheme.surfaceRaised.opacity(0.7), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .stroke(CinemaTheme.line.opacity(0.9), lineWidth: 1)
        )
    }

    /// Win bar: 片源语 → 译文语 (compact menus).
    private var languagePair: some View {
        HStack(spacing: 4) {
            languageMenu(
                title: LanguageOptions.sourceOption(for: session.settings.sourceLang).shortLabel,
                help: "片源语言（识别）",
                options: LanguageOptions.sources,
                selected: LanguageOptions.normalizeSource(session.settings.sourceLang),
                enabled: true
            ) { code in
                Task { await session.setSourceLanguage(code) }
            }

            Text("→")
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(CinemaTheme.muted.opacity(0.75))
                .allowsHitTesting(false)

            languageMenu(
                title: LanguageOptions.targetOption(for: session.settings.translateTarget).shortLabel,
                help: session.settings.translateEnabled ? "译文语言" : "译文语言（选择后将启用翻译）",
                options: LanguageOptions.targets,
                selected: LanguageOptions.normalizeTarget(session.settings.translateTarget),
                enabled: true
            ) { code in
                Task { await session.setTranslateTarget(code) }
            }
            .opacity(session.settings.translateEnabled ? 1 : 0.7)
        }
            .padding(.horizontal, 6)
            .frame(height: ChromeIconButton.hitSize)
            .fixedSize(horizontal: true, vertical: false)
            .background(CinemaTheme.surfaceRaised.opacity(0.7), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(CinemaTheme.line.opacity(0.9), lineWidth: 1)
            )
    }

    private func languageMenu(
        title: String,
        help: String,
        options: [LanguageOptions.Option],
        selected: String,
        enabled: Bool,
        onSelect: @escaping (String) -> Void
    ) -> some View {
        Menu {
            ForEach(options) { opt in
                Button {
                    onSelect(opt.code)
                } label: {
                    if opt.code == selected {
                        Label(opt.fullLabel, systemImage: "checkmark")
                    } else {
                        Text(opt.fullLabel)
                    }
                }
            }
        } label: {
            HStack(spacing: 3) {
                Text(title)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(enabled ? CinemaTheme.text : CinemaTheme.muted)
                    .lineLimit(1)
                Image(systemName: "chevron.up.chevron.down")
                    .font(.system(size: 8, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
            }
            .padding(.horizontal, 6)
            .frame(height: ChromeIconButton.hitSize)
            .fixedSize(horizontal: true, vertical: false)
            .contentShape(Rectangle())
        }
        .menuStyle(.borderlessButton)
        .menuIndicator(.hidden)
        .disabled(!enabled)
        .help(help)
        .fixedSize(horizontal: true, vertical: false)
    }

    private var subtitleControls: some View {
        HStack(spacing: 2) {
            subtitleChip("译文", mode: .zh, shortcut: "1")
            subtitleChip("原文", mode: .source, shortcut: "2")
            subtitleChip("双语", mode: .dual, shortcut: "3")
        }
        .padding(2)
        .frame(height: ChromeIconButton.hitSize)
        .fixedSize(horizontal: true, vertical: false)
        .background(CinemaTheme.surfaceRaised.opacity(0.7), in: Capsule())
    }

    private func subtitleChip(_ title: String, mode: SubtitleDisplayMode, shortcut: String) -> some View {
        let on = session.subtitleMode == mode
        let enabled = session.canChangeSubtitleMode
        return Button {
            Task { await session.setSubtitleMode(mode) }
        } label: {
            Text(title)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(on && enabled ? CinemaTheme.bg : CinemaTheme.muted)
                .padding(.horizontal, 8)
                .frame(height: ChromeIconButton.hitSize - 4)
                .background(on && enabled ? CinemaTheme.accent : Color.clear, in: Capsule())
        }
        .buttonStyle(.plain)
        .disabled(!enabled)
        .opacity(enabled ? 1 : 0.45)
        .help("字幕：\(title)（\(shortcut)）")
    }

    private var utilityControls: some View {
        HStack(spacing: 4) {
            ChromeIconButton(
                systemName: session.isRecording ? "stop.circle.fill" : "record.circle",
                help: session.isRecording ? "停止录制" : "录制（⌘R）",
                isDanger: session.isRecording,
                disabled: !session.canRecord
            ) {
                Task { await session.toggleRecording() }
            }
            ChromeIconButton(
                systemName: session.lan.isRunning ? "wifi" : "wifi.slash",
                help: session.lan.isRunning ? "关闭局域网" : "局域网分享",
                isOn: session.lan.isRunning,
                disabled: !session.canToggleLan
            ) {
                session.toggleLanShare()
            }
            ChromeIconButton(
                systemName: session.isFullscreen ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right",
                help: "全屏（F）"
            ) {
                session.toggleFullscreen()
            }
            ChromeIconButton(systemName: "list.bullet", help: "播放列表（⌘L）") {
                session.showPlaylist = true
            }
            ChromeIconButton(
                systemName: isFavorite ? "star.fill" : "star",
                help: "收藏（⌘D）",
                isOn: isFavorite,
                disabled: !session.canFavorite
            ) {
                session.toggleFavorite()
            }
            ChromeIconButton(systemName: "gearshape", help: "设置（⌘,）") {
                session.showSettings = true
            }
        }
    }

    private var shownPosition: Double {
        if let scrubFraction, mpv.duration > 0 {
            return mpv.duration * scrubFraction
        }
        return mpv.position
    }

    private var isFavorite: Bool {
        guard let path = mpv.mediaPath else { return false }
        return session.favorites.contains(path)
    }

    private func formatTime(_ seconds: Double) -> String {
        guard seconds.isFinite && seconds >= 0 else { return "0:00" }
        let s = Int(seconds.rounded(.down))
        let h = s / 3600
        let m = (s % 3600) / 60
        let sec = s % 60
        if h > 0 { return String(format: "%d:%02d:%02d", h, m, sec) }
        return String(format: "%d:%02d", m, sec)
    }
}
