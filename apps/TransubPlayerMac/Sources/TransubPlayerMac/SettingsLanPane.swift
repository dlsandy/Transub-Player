import SwiftUI

/// Win Settings tab · 局域网（Mac share is current-media scoped）
struct SettingsLanPane: View {
    @EnvironmentObject private var session: PlayerSession

    var body: some View {
        Form {
            Section {
                Toggle("启动时开启局域网访问", isOn: $session.settings.lanShareEnabled)
                SecureField("访问密码（可选）", text: $session.settings.lanSharePassword)
                Text("设了密码后扫码需输入；留空可直接进。Mac 端密码校验将随服务扩展接通。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                LabeledContent("端口") {
                    Stepper(value: $session.settings.lanSharePort, in: 1024...65535, step: 1) {
                        Text("\(session.settings.lanSharePort)")
                            .monospacedDigit()
                    }
                }
                Text("若端口被占用会自动尝试邻近端口。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            } header: {
                Text("扫码播放")
            } footer: {
                Text("同一 Wi‑Fi；识别/翻译在电脑完成，手机只播与切字幕。当前 Mac 版分享正在播放的文件。")
            }

            Section("状态") {
                if session.lan.isRunning {
                    Text(session.lan.urlText.isEmpty ? "运行中" : session.lan.urlText)
                        .textSelection(.enabled)
                    Button("停止分享") { session.lan.stop() }
                } else {
                    Text("未运行")
                        .foregroundStyle(.secondary)
                    Button("立即开启") {
                        session.toggleLanShare()
                    }
                    .disabled(!session.canToggleLan)
                }
                if !session.lan.errorText.isEmpty {
                    Text(session.lan.errorText)
                        .font(.caption)
                        .foregroundStyle(.red)
                }
            }
        }
        .formStyle(.grouped)
    }
}
