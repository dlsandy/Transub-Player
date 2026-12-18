import SwiftUI

/// First-run setup: preferences → install → done (Win `SetupWizardWindow` parity).
struct SetupWizardView: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @Environment(\.dismiss) private var dismiss

    @State private var step = 0
    @State private var translateEnabled = true
    @State private var translateTarget = "zh"
    @State private var associatePlayback = true
    @State private var busy = false
    @State private var cancelRequested = false
    @State private var installProgress = ""
    @State private var installBlockHint = ""
    @State private var assocError = ""
    @State private var detect = SetupDetectResult(
        hasMpv: true, hasAsrModel: false, hasLlamaRuntime: false, hasGguf: false
    )

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider().overlay(CinemaTheme.line)
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    Text("选择语言与翻译，然后安装或跳过。")
                        .font(.system(size: 13))
                        .foregroundStyle(CinemaTheme.muted)
                        .fixedSize(horizontal: false, vertical: true)

                    stepPills

                    switch step {
                    case 0: prefsPanel
                    case 1: installPanel
                    default: donePanel
                    }
                }
                .padding(22)
            }
            Divider().overlay(CinemaTheme.line)
            footer
        }
        .frame(width: 640, height: 620)
        .background(CinemaTheme.bg)
        .preferredColorScheme(.dark)
        .interactiveDismissDisabled(busy)
        .onAppear {
            translateEnabled = session.settings.translateEnabled
            translateTarget = LanguageOptions.normalizeTarget(session.settings.translateTarget)
            refreshDetect()
        }
    }

    private var header: some View {
        HStack(spacing: 10) {
            if let ns = BrandAssets.appIcon {
                Image(nsImage: ns)
                    .resizable()
                    .frame(width: 18, height: 18)
            }
            Text("初次配置")
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(CinemaTheme.text)
            Spacer()
            Button {
                skipAndClose()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
                    .frame(width: 28, height: 28)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(busy)
            .help("关闭")
        }
        .padding(.horizontal, 16)
        .frame(height: 40)
        .background(CinemaTheme.surface)
    }

    private var stepPills: some View {
        HStack(spacing: 8) {
            stepPill(index: 0, title: "1 · 偏好")
            stepPill(index: 1, title: "2 · 安装")
            stepPill(index: 2, title: "3 · 完成")
            Spacer(minLength: 0)
        }
    }

    private func stepPill(index: Int, title: String) -> some View {
        let active = step == index
        return Text(title)
            .font(.system(size: 13, weight: active ? .semibold : .regular))
            .foregroundStyle(active ? CinemaTheme.accent : CinemaTheme.muted)
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(active ? Color(red: 0.239, green: 0.180, blue: 0.039) : Color.clear)
            )
    }

    private var prefsPanel: some View {
        card {
            Text("翻译")
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(CinemaTheme.muted)
            Text("翻译可选，需要时再在设置中安装。")
                .font(.system(size: 13))
                .foregroundStyle(CinemaTheme.muted)
                .fixedSize(horizontal: false, vertical: true)

            Toggle("开启翻译", isOn: $translateEnabled)
                .toggleStyle(.checkbox)
                .foregroundStyle(CinemaTheme.text)

            if translateEnabled {
                VStack(alignment: .leading, spacing: 6) {
                    Text("译文语言")
                        .font(.system(size: 14))
                        .foregroundStyle(CinemaTheme.text)
                    Picker("", selection: $translateTarget) {
                        ForEach(LanguageOptions.targets) { opt in
                            Text(opt.fullLabel).tag(opt.code)
                        }
                    }
                    .labelsHidden()
                    .frame(maxWidth: 280, alignment: .leading)
                }
            }

            Text("其它播放偏好可稍后在设置中调整。缺识别模型时打开影片会再提示下载。")
                .font(.system(size: 13))
                .foregroundStyle(CinemaTheme.muted)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private var installPanel: some View {
        card {
            Text("2 · 安装")
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(CinemaTheme.muted)
            Text("播放组件 libmpv 与识别模型可现在下载，也可稍后打开影片时再下。翻译组件可选。")
                .font(.system(size: 13))
                .foregroundStyle(CinemaTheme.muted)
                .fixedSize(horizontal: false, vertical: true)

            statusLine(
                detect.hasMpv
                    ? "播放组件 libmpv：已就绪"
                    : "播放组件 libmpv：未安装（请执行 brew install mpv）"
            )
            statusLine(
                detect.hasAsrModel
                    ? "识别模型 whisper turbo：已就绪"
                    : "识别模型 whisper turbo：未安装（约 1.6 GB）"
            )
            statusLine(mtStatusText)

            if showDownloadButton {
                Button {
                    Task { await runInstall() }
                } label: {
                    Text("下载缺失组件")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(Color(red: 0.078, green: 0.071, blue: 0.043))
                        .padding(.horizontal, 14)
                        .padding(.vertical, 8)
                        .background(
                            RoundedRectangle(cornerRadius: 7, style: .continuous)
                                .fill(CinemaTheme.accent)
                        )
                }
                .buttonStyle(.plain)
                .disabled(busy)
                .padding(.top, 4)
            }

            if !installProgress.isEmpty {
                Text(installProgress)
                    .font(.system(size: 13))
                    .foregroundStyle(CinemaTheme.muted)
                    .lineLimit(6)
                    .padding(.top, 8)
            }

            if !installBlockHint.isEmpty {
                Text(installBlockHint)
                    .font(.system(size: 13))
                    .foregroundStyle(CinemaTheme.danger)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.top, 4)
            }

            if engine.modelDownloads.asr.isActive {
                ModelDownloadMeter(track: engine.modelDownloads.asr)
                    .padding(.top, 6)
            }
            if engine.modelDownloads.mt.isActive {
                ModelDownloadMeter(track: engine.modelDownloads.mt)
                    .padding(.top, 6)
            }
        }
        .onAppear { refreshInstallUi() }
    }

    private var donePanel: some View {
        VStack(alignment: .leading, spacing: 12) {
            card {
                Text("配置已保存")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
                Text(doneSummary)
                    .font(.system(size: 13))
                    .foregroundStyle(CinemaTheme.muted)
                    .lineSpacing(4)
                    .fixedSize(horizontal: false, vertical: true)
            }

            card {
                Text("关联常见视频/音频文件")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(CinemaTheme.muted)
                Toggle("关联常见视频/音频文件", isOn: $associatePlayback)
                    .toggleStyle(.checkbox)
                    .foregroundStyle(CinemaTheme.text)
                    .onChange(of: associatePlayback) { _, _ in
                        assocError = ""
                    }
                Text("在 Finder 中双击即可用本播放器打开（mkv / mp4 / mp3 等）。可稍后在系统「信息」中更改。")
                    .font(.system(size: 13))
                    .foregroundStyle(CinemaTheme.muted)
                    .fixedSize(horizontal: false, vertical: true)
                if !assocError.isEmpty {
                    Text(assocError)
                        .font(.system(size: 13))
                        .foregroundStyle(CinemaTheme.danger)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Text("现在可以打开影片。成片级字幕请用 Transub。")
                    .font(.system(size: 13))
                    .foregroundStyle(CinemaTheme.muted)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .onAppear { refreshDetect() }
    }

    private var footer: some View {
        HStack {
            Button("跳过") { skipAndClose() }
                .disabled(busy)
            Spacer()
            if step > 0 && !busy {
                Button("上一步") { step -= 1 }
            }
            Button(primaryLabel) {
                Task { await onPrimary() }
            }
            .buttonStyle(.borderedProminent)
            .tint(CinemaTheme.accent)
            .foregroundStyle(Color(red: 0.078, green: 0.071, blue: 0.043))
            .keyboardShortcut(.defaultAction)
        }
        .padding(.horizontal, 22)
        .padding(.vertical, 12)
        .background(CinemaTheme.surface)
    }

    private var primaryLabel: String {
        if busy { return "取消安装" }
        return step == 2 ? "完成" : "下一步"
    }

    private var showDownloadButton: Bool {
        let need = SetupWizard.needsInstall(appliedSettingsSnapshot)
            || SetupWizard.needsOptionalMtInstall(appliedSettingsSnapshot)
        return need && !busy
    }

    private var mtStatusText: String {
        if !translateEnabled {
            return "翻译组件：已关闭（仅显示原文）"
        }
        if detect.hasLlamaRuntime && detect.hasGguf {
            return "翻译组件：已就绪"
        }
        return "翻译组件：未安装（运行时约 32 MB + 模型约 2.5 GB）"
    }

    private var doneSummary: String {
        var lines: [String] = [
            detect.hasMpv ? "播放组件：就绪" : "播放组件：未就绪（请 brew install mpv）",
            detect.hasAsrModel ? "识别：whisper turbo 已就绪" : "识别：模型未安装（可在设置 → 模型下载）",
        ]
        if translateEnabled {
            lines.append(detect.hasLlamaRuntime ? "翻译运行时：就绪" : "翻译运行时：未就绪")
            lines.append(detect.hasGguf ? "翻译模型：就绪" : "翻译模型：未就绪")
        } else {
            lines.append("翻译：已关闭（仅原文）")
        }
        lines.append(associatePlayback ? "播放文件关联：将写入常见视频/音频" : "播放文件关联：不修改")
        return lines.joined(separator: "\n")
    }

    private var appliedSettingsSnapshot: MacPlayerSettings {
        var s = session.settings
        s.translateEnabled = translateEnabled
        s.translateTarget = LanguageOptions.normalizeTarget(translateTarget)
        return s
    }

    @ViewBuilder
    private func card<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            content()
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(CinemaTheme.surface)
                .overlay(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .stroke(CinemaTheme.line, lineWidth: 1)
                )
        )
    }

    private func statusLine(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 14))
            .foregroundStyle(CinemaTheme.text)
            .fixedSize(horizontal: false, vertical: true)
    }

    private func refreshDetect() {
        detect = SetupWizard.detect(appliedSettingsSnapshot)
    }

    private func refreshInstallUi() {
        refreshDetect()
        let needCore = SetupWizard.needsInstall(appliedSettingsSnapshot)
        let needMt = SetupWizard.needsOptionalMtInstall(appliedSettingsSnapshot)
        if !detect.hasMpv {
            installBlockHint = "未找到 libmpv。请先执行 brew install mpv，然后重启播放器。"
        } else if needCore {
            installBlockHint = "可先下载缺失组件，也可点「下一步」稍后在打开影片时下载。"
        } else if needMt {
            installBlockHint = "翻译组件可选；跳过仍可看原文，需要译文时再到设置 → 模型安装。"
        } else {
            installBlockHint = ""
        }
    }

    private func applyPreferencesToSettings() {
        session.settings.translateEnabled = translateEnabled
        session.settings.translateTarget = LanguageOptions.normalizeTarget(translateTarget)
        session.settings.save()
    }

    private func skipAndClose() {
        guard !busy else { return }
        applyPreferencesToSettings()
        SetupWizard.markComplete(&session.settings)
        session.showSetupWizard = false
        dismiss()
    }

    private func finishAndClose() {
        guard !busy else { return }
        if associatePlayback {
            let result = SetupWizard.applyPlaybackAssociations(&session.settings)
            if result.failed > 0 && result.succeeded == 0 {
                assocError = result.lastError
                    ?? "关联失败（\(result.failed)）"
                return
            }
            if result.failed > 0, let err = result.lastError {
                // Partial success — still finish, but keep a soft note.
                session.statusText = "文件关联部分成功 · \(err)"
            }
        }
        applyPreferencesToSettings()
        SetupWizard.markComplete(&session.settings)
        Task { await session.applySettings() }
        session.showSetupWizard = false
        dismiss()
    }

    private func onPrimary() async {
        if busy {
            cancelRequested = true
            return
        }
        if step == 0 {
            applyPreferencesToSettings()
            step = 1
            refreshInstallUi()
            return
        }
        if step == 1 {
            step = 2
            refreshDetect()
            return
        }
        finishAndClose()
    }

    private func runInstall() async {
        guard !busy else { return }
        applyPreferencesToSettings()
        let snap = session.settings
        if !SetupWizard.needsInstall(snap) && !SetupWizard.needsOptionalMtInstall(snap) {
            refreshInstallUi()
            return
        }
        if !SetupWizard.hasLibmpv() {
            installBlockHint = "未找到 libmpv。请先执行 brew install mpv。"
            return
        }

        busy = true
        cancelRequested = false
        installProgress = "正在下载并安装…"
        installBlockHint = ""
        defer {
            busy = false
            refreshInstallUi()
        }

        do {
            try await SetupWizard.ensureAllComponents(
                session: session,
                status: { line in
                    installProgress = line
                },
                cancelRequested: { cancelRequested }
            )
            installProgress = "所有必需组件已就绪。"
            refreshDetect()
        } catch is CancellationError {
            installProgress = "已取消"
        } catch {
            installProgress = "安装失败：\(error.localizedDescription)"
        }
    }
}
