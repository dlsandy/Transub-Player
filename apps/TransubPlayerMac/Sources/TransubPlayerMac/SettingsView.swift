import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct SettingsView: View {
    @EnvironmentObject private var session: PlayerSession
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Picker("源语言", selection: $session.settings.sourceLang) {
                        Text("自动").tag("auto")
                        Text("日本語").tag("ja")
                        Text("한국어").tag("ko")
                        Text("English").tag("en")
                        Text("中文").tag("zh")
                        Text("Español").tag("es")
                    }
                    Toggle("启用翻译", isOn: $session.settings.translateEnabled)
                    Picker("目标语言", selection: $session.settings.translateTarget) {
                        Text("简体中文").tag("zh")
                        Text("繁體中文").tag("zh-Hant")
                        Text("English").tag("en")
                        Text("Español").tag("es")
                        Text("Português (Brasil)").tag("pt-BR")
                        Text("日本語").tag("ja")
                        Text("한국어").tag("ko")
                        Text("Русский").tag("ru")
                    }
                    TextField("LLM 地址", text: $session.settings.llmBaseUrl)
                    Toggle("打开后立即播放（字幕陆续跟上）", isOn: $session.settings.playImmediatelyOnOpen)
                    Toggle("等待译文后再播放", isOn: $session.settings.waitForFirstZhBeforePlay)
                        .disabled(!session.settings.translateEnabled)
                    if session.settings.waitForFirstZhBeforePlay {
                        LabeledContent("译文至少覆盖到（分钟）") {
                            Stepper(value: $session.settings.waitForZhMinutes, in: 0...10, step: 0.5) {
                                Text(session.settings.waitForZhMinutes <= 0.05
                                     ? "首批"
                                     : String(format: "%.1f", session.settings.waitForZhMinutes))
                                    .monospacedDigit()
                            }
                        }
                    }
                    Button {
                        Task { await session.retryRuntimeDownload() }
                    } label: {
                        Label("下载 Whisper turbo", systemImage: "arrow.down.circle")
                    }
                } header: {
                    Text("识别与翻译")
                } footer: {
                    Text("翻译需本机 llama-server；不可用时自动降级为原文。大陆网络会优先走 hf-mirror。")
                }

                Section("播放") {
                    LabeledContent("音量") {
                        Slider(
                            value: Binding(
                                get: { Double(session.settings.volume) },
                                set: { session.settings.volume = Int($0) }
                            ),
                            in: 0...130
                        )
                    }
                    LabeledContent("快进/退（秒）") {
                        Stepper(value: $session.settings.seekStep, in: 1...60, step: 1) {
                            Text("\(Int(session.settings.seekStep))")
                                .monospacedDigit()
                        }
                    }
                    LabeledContent("微调（Shift）") {
                        Stepper(value: $session.settings.seekFine, in: 0.5...10, step: 0.5) {
                            Text(String(format: "%.1f", session.settings.seekFine))
                                .monospacedDigit()
                        }
                    }
                    LabeledContent("大跳（⌘/⌃）") {
                        Stepper(value: $session.settings.seekLarge, in: 10...120, step: 5) {
                            Text("\(Int(session.settings.seekLarge))")
                                .monospacedDigit()
                        }
                    }
                    Toggle("记住播放位置并续播", isOn: $session.settings.rememberPosition)
                    Toggle("窗口置顶", isOn: $session.settings.alwaysOnTop)
                        .onChange(of: session.settings.alwaysOnTop) { _, _ in
                            session.applyAlwaysOnTop()
                        }
                }

                Section("画面") {
                    Toggle("画质增强", isOn: $session.settings.enhance)
                    LabeledContent("对比度") {
                        Slider(value: $session.settings.contrast, in: -100...100)
                    }
                    LabeledContent("亮度") {
                        Slider(value: $session.settings.brightness, in: -100...100)
                    }
                    LabeledContent("饱和度") {
                        Slider(value: $session.settings.saturation, in: -100...100)
                    }
                    HStack {
                        TextField("LUT 文件", text: $session.settings.lutPath)
                        Button("选取…", action: pickLut)
                    }
                }
            }
            .formStyle(.grouped)
            .navigationTitle("设置")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("完成") {
                        Task {
                            await session.applySettings()
                            dismiss()
                        }
                    }
                    .keyboardShortcut(.defaultAction)
                }
            }
        }
        .frame(width: 540, height: 620)
    }

    private func pickLut() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.data]
        if let cube = UTType(filenameExtension: "cube") {
            panel.allowedContentTypes.append(cube)
        }
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        session.settings.lutPath = url.path
    }
}
