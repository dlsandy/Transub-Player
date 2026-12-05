import SwiftUI

/// System menu bar — File / Playback / Subtitles / Tools.
/// Every action is either always valid, or `.disabled` when the scene forbids it.
struct AppCommands: Commands {
    @ObservedObject var session: PlayerSession

    var body: some Commands {
        CommandGroup(replacing: .newItem) {
            Button("打开…") {
                NotificationCenter.default.post(name: .transubOpenMedia, object: nil)
            }
            .keyboardShortcut("o", modifiers: .command)

            Button("打开链接…") {
                session.showOpenUrl = true
            }
            .keyboardShortcut("o", modifiers: [.command, .shift])

            Divider()

            Button("播放列表…") {
                session.showPlaylist = true
            }
            .keyboardShortcut("l", modifiers: .command)

            Menu("最近打开的文件") {
                if session.recent.items.isEmpty {
                    Button("无记录") {}
                        .disabled(true)
                } else {
                    ForEach(session.recent.items.prefix(10), id: \.self) { path in
                        Button(URL(fileURLWithPath: path).lastPathComponent) {
                            Task { await session.open(path: path) }
                        }
                        .disabled(!session.recentPathExists(path))
                    }
                    Divider()
                    Button("清除最近记录") { session.recent.clear() }
                        .disabled(!session.canClearRecent)
                }
            }
        }

        CommandGroup(replacing: .appSettings) {
            Button("设置…") {
                session.showSettings = true
            }
            .keyboardShortcut(",", modifiers: .command)
        }

        CommandMenu("播放") {
            Button(session.mpv.paused ? "播放" : "暂停") {
                Task { await session.togglePause() }
            }
            .keyboardShortcut("p", modifiers: .command)
            .disabled(!session.canTogglePause)

            Button("停止") {
                Task { await session.stopPlayback() }
            }
            .disabled(!session.canStop)

            Divider()

            Button("上一项") { Task { await session.playPreviousIfAny() } }
                .disabled(!session.canPlayPrevious)
            Button("下一项") { Task { await session.playNextIfAny() } }
                .disabled(!session.canPlayNext)

            Divider()

            Button(session.mpv.muted ? "取消静音" : "静音") {
                Task { await session.toggleMute() }
            }
            .disabled(!session.canMute)

            Button("加速") { Task { await session.cycleSpeed(forward: true) } }
                .disabled(!session.canChangeSpeed || session.mpv.speed >= (MpvPlayer.speedSteps.last ?? 2))
            Button("减速") { Task { await session.cycleSpeed(forward: false) } }
                .disabled(!session.canChangeSpeed || session.mpv.speed <= (MpvPlayer.speedSteps.first ?? 0.5))

            Divider()

            Button(session.isFullscreen ? "退出全屏" : "进入全屏") {
                session.toggleFullscreen()
            }
            .keyboardShortcut("f", modifiers: [.command, .control])

            Button("收藏 / 取消收藏") {
                session.toggleFavorite()
            }
            .keyboardShortcut("d", modifiers: .command)
            .disabled(!session.canFavorite)

            Button("截图") {
                Task { await session.takeScreenshot() }
            }
            .keyboardShortcut("s", modifiers: [.command, .shift])
            .disabled(!session.canScreenshot)
        }

        CommandMenu("字幕") {
            Button("译文") {
                Task { await session.setSubtitleMode(.zh) }
            }
            .keyboardShortcut("1", modifiers: .command)
            .disabled(!session.canChangeSubtitleMode)

            Button("原文") {
                Task { await session.setSubtitleMode(.source) }
            }
            .keyboardShortcut("2", modifiers: .command)
            .disabled(!session.canChangeSubtitleMode)

            Button("双语") {
                Task { await session.setSubtitleMode(.dual) }
            }
            .keyboardShortcut("3", modifiers: .command)
            .disabled(!session.canChangeSubtitleMode)

            Divider()

            Button("从播放头重新识别") {
                Task { await session.restartAsrFromPlayhead() }
            }
            .keyboardShortcut("r", modifiers: [.command, .shift])
            .disabled(!session.canRestartAsr)
        }

        CommandMenu("工具") {
            Button(session.isRecording ? "停止录制" : "开始录制") {
                Task { await session.toggleRecording() }
            }
            .keyboardShortcut("r", modifiers: .command)
            .disabled(!session.canRecord)

            Button(session.lan.isRunning ? "关闭局域网分享" : "局域网分享") {
                session.toggleLanShare()
            }
            .keyboardShortcut("s", modifiers: [.command, .option])
            .disabled(!session.canToggleLan)

            Button(session.settings.alwaysOnTop ? "取消置顶" : "窗口置顶") {
                session.settings.alwaysOnTop.toggle()
                session.settings.save()
                session.applyAlwaysOnTop()
            }

            Divider()

            Button("下载 Whisper 模型") {
                Task { await session.downloadAsrModel() }
            }

            Button("检测引擎") {
                Task { _ = await session.engine.ping() }
            }

            Divider()

            Button("关闭全部进程") {
                Task { await session.shutdown() }
            }
        }
    }
}
