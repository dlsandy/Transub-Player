import SwiftUI

/// Right-click menu on the video surface — Win-style quick actions with scene gating.
struct PlayerContextMenuModifier: ViewModifier {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var mpv: MpvPlayer

    func body(content: Content) -> some View {
        content.contextMenu {
            Button(mpv.paused ? "播放" : "暂停") {
                Task { await session.togglePause() }
            }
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

            Menu("字幕") {
                Button("译文") { Task { await session.setSubtitleMode(.zh) } }
                    .disabled(!session.canChangeSubtitleMode)
                Button("原文") { Task { await session.setSubtitleMode(.source) } }
                    .disabled(!session.canChangeSubtitleMode)
                Button("双语") { Task { await session.setSubtitleMode(.dual) } }
                    .disabled(!session.canChangeSubtitleMode)
                Divider()
                Button("从播放头重新识别") {
                    Task { await session.restartAsrFromPlayhead() }
                }
                .disabled(!session.canRestartAsr)
            }

            Menu("速度") {
                ForEach(MpvPlayer.speedSteps, id: \.self) { s in
                    Button(String(format: "%.2gx%@", s, abs(mpv.speed - s) < 0.01 ? " ✓" : "")) {
                        Task { await mpv.setSpeed(s) }
                    }
                    .disabled(!session.canChangeSpeed)
                }
            }

            Button(session.settings.enhance ? "关闭画质增强" : "开启画质增强") {
                Task { await session.toggleEnhance() }
            }
            .disabled(!session.hasMedia)

            Divider()

            Button("截图") { Task { await session.takeScreenshot() } }
                .disabled(!session.canScreenshot)

            Button(session.isFullscreen ? "退出全屏" : "全屏") {
                session.toggleFullscreen()
            }

            Divider()

            Button("播放列表…") { session.showPlaylist = true }
            Button("设置…") { session.showSettings = true }
        }
    }
}

extension View {
    func playerContextMenu() -> some View {
        modifier(PlayerContextMenuModifier())
    }
}
