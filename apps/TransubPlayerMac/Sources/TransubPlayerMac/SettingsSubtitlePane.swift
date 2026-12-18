import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// Win Settings tab · 字幕
struct SettingsSubtitlePane: View {
    @EnvironmentObject private var session: PlayerSession

    var body: some View {
        Form {
            Section {
                Picker("字幕来源", selection: Binding(
                    get: { session.settings.subtitleSourceKind },
                    set: { kind in
                        session.settings.subtitleSourceKind = kind
                        if session.hasMedia {
                            Task { await session.selectSubtitleSource(kind) }
                        }
                    }
                )) {
                    ForEach(SubtitleSourceKind.allCases) { kind in
                        Text(kind.label).tag(kind)
                    }
                }
                Text("无字幕 / 联网字幕 / 本地字幕 / 实时字幕 — 与底栏、右键菜单一致。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Toggle("实时模式下优先同目录外挂", isOn: $session.settings.preferExternalSubtitle)
                    .disabled(session.settings.subtitleSourceKind != .live)
                Toggle("实时模式下无外挂时先搜联网字幕", isOn: $session.settings.fetchOnlineSubtitles)
                    .disabled(session.settings.subtitleSourceKind != .live)
            } header: {
                Text("字幕来源")
            }

            Section {
                Toggle("改善日语错词与译后杂质", isOn: $session.settings.textSanitizeEnabled)
                Text("轻量清洗；成片级请用 Transub。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Picker("观看策略", selection: Binding(
                    get: { session.settings.watchStrategyValue },
                    set: { session.settings.applyWatchStrategy($0) }
                )) {
                    ForEach(WatchStrategy.allCases) { s in
                        Text(s.label).tag(s)
                    }
                }
                Text("收口「尽快开看 / 等译文」；常用页还可细调立即播放。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Toggle("Transub 成片就绪后自动加载", isOn: $session.settings.autoLoadFinishedSubtitle)
            } header: {
                Text("字幕生成")
            }

            Section("显示") {
                Picker("默认显示", selection: Binding(
                    get: { session.settings.subtitleDisplayMode },
                    set: { session.settings.subtitleMode = $0.rawValue }
                )) {
                    ForEach(SubtitleDisplayMode.allCases) { mode in
                        Text(mode.label).tag(mode)
                    }
                }
                Toggle("打开时显示字幕", isOn: $session.settings.subVisibleOnStart)
                Toggle("粗体", isOn: $session.settings.subBold)

                Picker("字体", selection: $session.settings.subFont) {
                    ForEach(Self.fontChoices, id: \.self) { name in
                        Text(name).tag(name)
                    }
                }
                LabeledContent("字幕同步（秒）") {
                    Stepper(value: $session.settings.subDelaySec, in: -10...10, step: 0.1) {
                        Text(String(format: "%+.1f", session.settings.subDelaySec))
                            .monospacedDigit()
                    }
                }
                LabeledContent("字号") {
                    Slider(value: $session.settings.subFontSize, in: 20...72, step: 2)
                    Text("\(Int(session.settings.subFontSize.rounded()))")
                        .monospacedDigit()
                        .frame(width: 28, alignment: .trailing)
                }
                LabeledContent("描边粗细") {
                    Slider(value: $session.settings.subBorderSize, in: 0...6, step: 0.5)
                    Text(String(format: "%.1f", session.settings.subBorderSize))
                        .monospacedDigit()
                        .frame(width: 28, alignment: .trailing)
                }
                LabeledContent("底部边距") {
                    Slider(value: $session.settings.subMarginY, in: 0...120, step: 4)
                    Text("\(Int(session.settings.subMarginY.rounded()))")
                        .monospacedDigit()
                        .frame(width: 28, alignment: .trailing)
                }
            }

            Section("术语表") {
                HStack {
                    TextField("术语表路径（可选）", text: $session.settings.glossaryPath)
                    Button("选取…", action: pickGlossary)
                    Button("清除") { session.settings.glossaryPath = "" }
                }
                Text("用于改善专有名词；留空则不使用。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private static let fontChoices = [
        "PingFang SC",
        "PingFang TC",
        "Hiragino Sans GB",
        "Songti SC",
        "Heiti SC",
        "STHeiti",
        "Arial Unicode MS",
        "Helvetica Neue",
    ]

    private func pickGlossary() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.plainText, .text]
        if let csv = UTType(filenameExtension: "csv") {
            panel.allowedContentTypes.append(csv)
        }
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        session.settings.glossaryPath = url.path
    }
}
