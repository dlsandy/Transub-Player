import AppKit
import SwiftUI

/// Win Settings tab · 常用
struct SettingsGeneralPane: View {
    @EnvironmentObject private var session: PlayerSession

    var body: some View {
        Form {
            Section {
                Toggle("优先同目录外挂字幕（.srt / .ass）", isOn: $session.settings.preferExternalSubtitle)
                Toggle("识别完成后保存字幕到视频目录", isOn: $session.settings.saveSubtitleBesideVideo)
                Text("原文与译文 .srt 写入影片同目录；关闭后仅保留应用内预览缓存。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Toggle("无外挂时自动原文提取", isOn: $session.settings.autoStartPreview)
                Toggle("开启翻译（无模型时先显示原文）", isOn: $session.settings.translateEnabled)
                Picker("译文语言", selection: Binding(
                    get: { LanguageOptions.normalizeTarget(session.settings.translateTarget) },
                    set: { code in Task { await session.setTranslateTarget(code) } }
                )) {
                    ForEach(LanguageOptions.targets) { opt in
                        Text(opt.fullLabel).tag(opt.code)
                    }
                }
                .disabled(!session.settings.translateEnabled)
                Toggle("打开后立即播放", isOn: $session.settings.playImmediatelyOnOpen)
                Text("默认开：先播，译文随后补齐。关掉则先等首批译文。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            } header: {
                Text("字幕来源")
            }

            Section("窗口") {
                Toggle("记住窗口大小和位置", isOn: $session.settings.rememberWindowBounds)
                Toggle("锁定长宽比调整窗口", isOn: $session.settings.lockWindowAspectRatio)
                    .onChange(of: session.settings.lockWindowAspectRatio) { _, on in
                        session.applyWindowAspectLock(on)
                    }
                Toggle("窗口置顶", isOn: $session.settings.alwaysOnTop)
                    .onChange(of: session.settings.alwaysOnTop) { _, _ in
                        session.applyAlwaysOnTop()
                    }
            }

            Section("文件与记录") {
                Toggle("记录最近打开的文件", isOn: $session.settings.rememberRecentFiles)
                LabeledContent("最近打开文件数量") {
                    Stepper(value: $session.settings.recentFilesMax, in: 5...30, step: 1) {
                        Text("\(session.settings.recentFilesMax)")
                            .monospacedDigit()
                    }
                }
                .disabled(!session.settings.rememberRecentFiles)

                HStack {
                    TextField("截图保存目录", text: $session.settings.screenshotDir)
                    Button("选取…", action: pickScreenshotDir)
                    Button("默认") { session.settings.screenshotDir = "" }
                }
                Text("留空则使用 ~/Library/Application Support/TransubPlayer/screenshots")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private func pickScreenshotDir() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        session.settings.screenshotDir = url.path
    }
}
