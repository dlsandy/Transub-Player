import SwiftUI

/// Win-parity settings shell — tabs mirror SettingsWindow order (关联 / RTX 等 Win-only 已省略).
struct SettingsView: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @Environment(\.dismiss) private var dismiss
    @State private var snapshot: MacPlayerSettings?
    @State private var tab: SettingsTab = .general

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                Picker("", selection: $tab) {
                    ForEach(SettingsTab.allCases) { item in
                        Text(item.label).tag(item)
                    }
                }
                .pickerStyle(.segmented)
                .padding(.horizontal, 16)
                .padding(.top, 12)
                .padding(.bottom, 8)

                Group {
                    switch tab {
                    case .general: SettingsGeneralPane()
                    case .playback: SettingsPlaybackPane()
                    case .subtitle: SettingsSubtitlePane()
                    case .models: SettingsModelsPane()
                    case .lan: SettingsLanPane()
                    case .advanced: SettingsAdvancedPane()
                    }
                }
                .environmentObject(session)
                .environmentObject(engine)
            }
            .navigationTitle("设置")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") {
                        if let snapshot {
                            session.settings = snapshot
                            session.applyAlwaysOnTop()
                            session.applyWindowAspectLock(snapshot.lockWindowAspectRatio)
                        }
                        dismiss()
                    }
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
        .frame(width: 640, height: 780)
        .onAppear {
            if snapshot == nil {
                snapshot = session.settings
            }
        }
    }
}

private enum SettingsTab: String, CaseIterable, Identifiable {
    case general, playback, subtitle, models, lan, advanced

    var id: String { rawValue }

    var label: String {
        switch self {
        case .general: return "常用"
        case .playback: return "播放"
        case .subtitle: return "字幕"
        case .models: return "模型"
        case .lan: return "局域网"
        case .advanced: return "高级"
        }
    }
}

/// Progress row under the ASR / translation download buttons.
struct ModelDownloadMeter: View {
    let track: ModelDownloadTrack

    var body: some View {
        switch track.phase {
        case .idle:
            EmptyView()
        case .ready:
            Text(track.statusText)
                .font(.caption)
                .foregroundStyle(.green)
                .fixedSize(horizontal: false, vertical: true)
        case .failed:
            Text(track.statusText)
                .font(.caption)
                .foregroundStyle(.red)
                .textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
        default:
            VStack(alignment: .leading, spacing: 6) {
                if let fraction = track.fraction {
                    ProgressView(value: fraction)
                        .progressViewStyle(.linear)
                } else {
                    ProgressView()
                        .controlSize(.small)
                }
                Text(track.statusText)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                if let line = track.sizeSpeedLine {
                    Text(line)
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.secondary)
                }
                if track.showsStallHint {
                    Text("这一路镜像失败了，正在换下一个。若最后失败，请检查网络或代理。")
                        .font(.caption2)
                        .foregroundStyle(.orange)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }
}
