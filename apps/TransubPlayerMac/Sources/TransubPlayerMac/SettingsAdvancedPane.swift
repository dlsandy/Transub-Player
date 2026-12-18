import AppKit
import SwiftUI

/// Win Settings tab · 高级（跳过 Windows 专属：更新源 / 文件关联 / RTX）
struct SettingsAdvancedPane: View {
    @EnvironmentObject private var session: PlayerSession

    var body: some View {
        Form {
            Section {
                TextField("翻译模型地址", text: $session.settings.translateUrl)
                Text("留空使用本机托管 \(ManagedMt.v1Url)")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                TextField("模型下载镜像（HuggingFace 端点）", text: $session.settings.hfEndpoint)
                Text("留空则自动测速并在需要时改用 hf-mirror。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            } header: {
                Text("网络")
            }

            Section("数据目录") {
                labeledPath("应用数据", SubtitleTrackResolver.defaultDataRoot().path)
                labeledPath("截图", session.settings.resolvedScreenshotDirectory.path)
                labeledPath("录制", MpvPlayer.recordingsDirectory.path)
                labeledPath("LUT", LutPresets.dir.path)
            }

            Section("初次配置") {
                Button("重新运行初次配置…") {
                    session.showSettings = false
                    DispatchQueue.main.async {
                        session.showSetupWizard = true
                    }
                }
                Text("翻译开关与模型下载向导（与 Windows 初次运行一致）。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }

            Section("关于") {
                LabeledContent("产品") {
                    Text("Transub Player")
                }
                Button("打开 Transub 官网…") {
                    session.openTransubSite()
                }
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
