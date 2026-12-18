import AppKit
import SwiftUI

/// Win Settings tab · 模型
struct SettingsModelsPane: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient

    var body: some View {
        Form {
            Section {
                Picker("源语言", selection: Binding(
                    get: { LanguageOptions.normalizeSource(session.settings.sourceLang) },
                    set: { code in Task { await session.setSourceLanguage(code) } }
                )) {
                    ForEach(LanguageOptions.sources) { opt in
                        Text(opt.fullLabel).tag(opt.code)
                    }
                }

                labeledPath("识别模型目录", SubtitleTrackResolver.defaultDataRoot()
                    .appendingPathComponent("models/asr", isDirectory: true).path)
                labeledPath("翻译运行库目录", ManagedMtModels.runtimeDir.path)

                HStack(spacing: 8) {
                    Image(systemName: ManagedAsrModels.isTurboInstalled()
                          ? "checkmark.circle.fill" : "arrow.down.circle")
                        .foregroundStyle(ManagedAsrModels.isTurboInstalled() ? .green : .secondary)
                    Text(ManagedAsrModels.isTurboInstalled()
                         ? "识别模型已安装 · 约 1.6 GB"
                         : "识别模型未安装 · 约 1.6 GB")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Button {
                    Task { await session.downloadAsrModel() }
                } label: {
                    Label(
                        engine.modelDownloads.asr.isActive
                            ? "正在下载…"
                            : (ManagedAsrModels.isTurboInstalled()
                                ? "重新检查识别模型"
                                : "下载 Whisper 识别模型（turbo）"),
                        systemImage: "arrow.down.circle"
                    )
                }
                .disabled(engine.modelDownloads.asr.isActive)
                ModelDownloadMeter(track: engine.modelDownloads.asr)
            } header: {
                Text("语音识别（Whisper）")
            } footer: {
                Text("首次识别约需下载 1.6 GB。下载前会测速；huggingface.co 连不上时会改用 hf-mirror。")
            }

            Section {
                Toggle("启用翻译", isOn: $session.settings.translateEnabled)
                Picker("翻译模型", selection: $session.settings.translateModelId) {
                    ForEach(ManagedMtModels.selectable) { spec in
                        Text(spec.label).tag(spec.id)
                    }
                }
                .disabled(!session.settings.translateEnabled)

                let selected = ManagedMtModels.spec(for: session.settings.translateModelId)
                Text(selected.hint)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)

                HStack(spacing: 8) {
                    Image(systemName: ManagedMtModels.isGgufInstalled(selected.id)
                          ? "checkmark.circle.fill" : "arrow.down.circle")
                        .foregroundStyle(ManagedMtModels.isGgufInstalled(selected.id) ? .green : .secondary)
                    Text(ManagedMtModels.isGgufInstalled(selected.id)
                         ? "模型已安装 · \(selected.sizeHint)"
                         : "模型未安装 · \(selected.sizeHint)")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    if ManagedMtModels.hasLlamaRuntime() {
                        Text("· 运行库就绪")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }

                HStack(spacing: 10) {
                    Button {
                        Task { await session.downloadMtRuntime(modelId: session.settings.translateModelId) }
                    } label: {
                        Label(
                            engine.modelDownloads.mt.isActive
                                ? "正在下载…"
                                : (ManagedMtModels.isReady(session.settings.translateModelId)
                                    ? "重新下载当前模型"
                                    : "下载当前模型"),
                            systemImage: "arrow.down.circle"
                        )
                    }
                    .disabled(!session.settings.translateEnabled || engine.modelDownloads.mt.isActive)

                    Button {
                        Task { await session.ensureManagedMt() }
                    } label: {
                        Label("启动本地翻译", systemImage: "play.circle")
                    }
                    .disabled(!session.settings.translateEnabled
                              || !ManagedMtModels.isReady(session.settings.translateModelId))

                    Button("打开模型目录") {
                        NSWorkspace.shared.open(ManagedMtModels.modelsDir)
                    }
                }
                ModelDownloadMeter(track: engine.modelDownloads.mt)

                if session.settings.translateEnabled,
                   let reason = session.engine.degradedReason, !reason.isEmpty {
                    Text("当前任务：翻译已降级（\(reason)）。点「下载/启动」或重新打开视频即可恢复。")
                        .font(.caption)
                        .foregroundStyle(.orange)
                        .fixedSize(horizontal: false, vertical: true)
                }
            } header: {
                Text("翻译模型（MT）")
            } footer: {
                Text("本机托管（与 Windows 一致）：TranslateGemma 通用 / Murasaki 日→中。目录 ~/Library/Application Support/TransubPlayer/advanced-llm，端口 \(ManagedMt.port)。")
            }
        }
        .formStyle(.grouped)
    }

    @ViewBuilder
    private func labeledPath(_ title: String, _ path: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title)
            HStack {
                Text(path)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .textSelection(.enabled)
                    .lineLimit(2)
                Spacer(minLength: 8)
                Button("打开") {
                    let url = URL(fileURLWithPath: path)
                    try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
                    NSWorkspace.shared.open(url)
                }
            }
        }
    }
}
