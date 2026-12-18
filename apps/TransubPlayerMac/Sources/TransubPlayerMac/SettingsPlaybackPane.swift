import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// Win Settings tab · 播放 (+ Mac 影调/画面)
struct SettingsPlaybackPane: View {
    @EnvironmentObject private var session: PlayerSession

    var body: some View {
        Form {
            Section("列表与续播") {
                Toggle("打开影片后自动播放", isOn: $session.settings.autoPlayOnOpen)
                Toggle("播完后自动播放列表中的下一个", isOn: $session.settings.autoPlayNext)
                Toggle("打开单文件时加入同目录其它媒体", isOn: $session.settings.addSameFolderToPlaylist)
                Toggle("预生成列表后续条目的字幕", isOn: $session.settings.prefetchPlaylistSubtitles)
                Text("预生成依赖后台队列，Mac 端将随引擎能力逐步接通。")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Toggle("记住播放进度（下次打开提示是否跳转）", isOn: $session.settings.rememberPosition)
            }

            Section {
                Toggle("字幕落后时从当前位置重识别", isOn: $session.settings.autoRestartAsrWhenLagging)
                Toggle("等译文覆盖到指定时长再播", isOn: $session.settings.waitForFirstZhBeforePlay)
                    .disabled(session.settings.playImmediatelyOnOpen)
                if session.settings.waitForFirstZhBeforePlay, !session.settings.playImmediatelyOnOpen {
                    LabeledContent("译文至少覆盖到（分钟）") {
                        Stepper(value: $session.settings.waitForZhMinutes, in: 0...10, step: 0.5) {
                            Text(session.settings.waitForZhMinutes <= 0.05
                                 ? "首批"
                                 : String(format: "%.1f", session.settings.waitForZhMinutes))
                                .monospacedDigit()
                        }
                    }
                }
                Toggle("直播流启用滚动识别", isOn: $session.settings.liveAsrEnabled)
                Toggle("TEN VAD 跳过静音窗", isOn: $session.settings.tenVadEnabled)
                Picker("识别时间戳抛光", selection: $session.settings.asrTimingPolish) {
                    Text("自动").tag("auto")
                    Text("开启").tag("on")
                    Text("关闭").tag("off")
                }
            } header: {
                Text("识别与追赶")
            } footer: {
                Text("落后重识别 / 直播 ASR / VAD / 抛光由引擎逐步接通；选项会先保存。")
            }

            Section("全屏") {
                Toggle("全屏时减少字幕追赶提示", isOn: $session.settings.fullscreenQuietOsd)
                Toggle("全屏自动隐藏控制栏", isOn: $session.settings.hideChromeInFullscreen)
                LabeledContent("隐藏延迟（秒）") {
                    Slider(value: $session.settings.fullscreenHideDelaySec, in: 1...8, step: 0.5)
                    Text(String(format: "%.1f", session.settings.fullscreenHideDelaySec))
                        .monospacedDigit()
                        .frame(width: 36, alignment: .trailing)
                }
                .disabled(!session.settings.hideChromeInFullscreen)
            }

            Section("播放默认值") {
                LabeledContent("默认音量") {
                    Slider(
                        value: Binding(
                            get: { Double(session.settings.volume) },
                            set: { session.settings.volume = Int($0.rounded()) }
                        ),
                        in: 0...130,
                        step: 5
                    )
                    Text("\(session.settings.volume)")
                        .monospacedDigit()
                        .frame(width: 36, alignment: .trailing)
                }
                Picker("默认倍速", selection: $session.settings.defaultSpeed) {
                    ForEach(MpvPlayer.contextMenuSpeedSteps, id: \.self) { s in
                        Text(speedLabel(s)).tag(s)
                    }
                }
                LabeledContent("快进/退（秒）") {
                    Stepper(value: $session.settings.seekStep, in: 1...60, step: 1) {
                        Text("\(Int(session.settings.seekStep))").monospacedDigit()
                    }
                }
                LabeledContent("精细步长") {
                    Stepper(value: $session.settings.seekFine, in: 0.5...10, step: 0.5) {
                        Text(String(format: "%.1f", session.settings.seekFine)).monospacedDigit()
                    }
                }
                LabeledContent("大步长") {
                    Stepper(value: $session.settings.seekLarge, in: 10...120, step: 5) {
                        Text("\(Int(session.settings.seekLarge))").monospacedDigit()
                    }
                }
                Picker("硬件解码", selection: $session.settings.hwDec) {
                    ForEach(HwDecMode.allCases) { mode in
                        Text(mode.label).tag(mode.rawValue)
                    }
                }
                Picker("画面缩放", selection: $session.settings.videoFit) {
                    ForEach(VideoFitMode.allCases) { mode in
                        Text(mode.label).tag(mode.rawValue)
                    }
                }
                Toggle("画质增强", isOn: $session.settings.enhance)
            }

            Section {
                Toggle("场景影调", isOn: $session.settings.sceneToneEnabled)
                Picker("偏好", selection: Binding(
                    get: { session.settings.sceneTonePref },
                    set: { session.settings.sceneTonePref = $0 }
                )) {
                    ForEach(SceneTonePreference.allCases) { pref in
                        Text(pref.label).tag(pref)
                    }
                }
                .disabled(!session.settings.sceneToneEnabled)
                Picker("强度", selection: Binding(
                    get: { session.settings.sceneToneIntensityValue },
                    set: { session.settings.sceneToneIntensityValue = $0 }
                )) {
                    ForEach(SceneToneIntensity.allCases) { level in
                        Text(level.label).tag(level)
                    }
                }
                .disabled(!session.settings.sceneToneEnabled)
                Toggle("播放中跟随", isOn: $session.settings.sceneToneFollow)
                    .disabled(!session.settings.sceneToneEnabled)
                Toggle("打开时自动开启", isOn: $session.settings.sceneToneAutoOnOpen)
            } header: {
                Text("场景影调")
            } footer: {
                Text("按当前画面自动估调；按住 Y 或右键「对比」可看原片。")
            }

            Section("画面调色") {
                gradeSlider("亮度", value: $session.settings.brightness)
                gradeSlider("对比度", value: $session.settings.contrast)
                gradeSlider("饱和度", value: $session.settings.saturation)
                gradeSlider("伽马", value: $session.settings.gamma)
                gradeSlider("色相", value: $session.settings.hue)
                gradeSlider("色温", value: $session.settings.temperature)
                gradeSlider("阴影", value: $session.settings.shadows)
                gradeSlider("高光", value: $session.settings.highlights)
                gradeSlider("清晰度", value: $session.settings.sharpness)
                Button("重置调色") {
                    session.settings.colorGrade = ColorGradeParams()
                    session.noteManualGradeEdit()
                }
                Toggle("自动加载同目录 LUT", isOn: $session.settings.lutAutoSidecar)
                HStack {
                    TextField("LUT 文件", text: $session.settings.lutPath)
                    Button("选取…", action: pickLut)
                }
            }
        }
        .formStyle(.grouped)
    }

    private func speedLabel(_ s: Double) -> String {
        if abs(s - 0.5) < 0.001 { return "0.5x" }
        if abs(s - 0.75) < 0.001 { return "0.75x" }
        if abs(s - 1.0) < 0.001 { return "1.0x" }
        if abs(s - 1.25) < 0.001 { return "1.25x" }
        if abs(s - 1.5) < 0.001 { return "1.5x" }
        if abs(s - 2.0) < 0.001 { return "2.0x" }
        return String(format: "%.2gx", s)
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
        session.noteManualGradeEdit()
    }

    @ViewBuilder
    private func gradeSlider(_ title: String, value: Binding<Double>) -> some View {
        LabeledContent(title) {
            Slider(value: value, in: -100...100)
                .onChange(of: value.wrappedValue) { _, _ in
                    session.noteManualGradeEdit()
                }
        }
    }
}
