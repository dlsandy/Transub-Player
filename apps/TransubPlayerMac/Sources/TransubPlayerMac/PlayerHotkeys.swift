import SwiftUI

/// Playback hotkeys aligned with Windows player habits (seek / mute / speed / FS).
/// Keys that require media are ignored when the current scene forbids the action.
struct PlayerHotkeys: ViewModifier {
    @EnvironmentObject private var session: PlayerSession

    func body(content: Content) -> some View {
        content
            .onKeyPress(.space) {
                guard session.canTogglePause else { return .ignored }
                Task { await session.togglePause() }
                return .handled
            }
            .onKeyPress("1") {
                guard session.canChangeSubtitleMode else { return .ignored }
                Task { await session.setSubtitleMode(.zh) }
                return .handled
            }
            .onKeyPress("2") {
                guard session.canChangeSubtitleMode else { return .ignored }
                Task { await session.setSubtitleMode(.source) }
                return .handled
            }
            .onKeyPress("3") {
                guard session.canChangeSubtitleMode else { return .ignored }
                Task { await session.setSubtitleMode(.dual) }
                return .handled
            }
            .onKeyPress("m") {
                guard session.canMute else { return .ignored }
                Task { await session.toggleMute() }
                return .handled
            }
            .onKeyPress("f") { session.toggleFullscreen(); return .handled }
            .onKeyPress("s") {
                guard session.canScreenshot else { return .ignored }
                Task { await session.takeScreenshot() }
                return .handled
            }
            .onKeyPress("e") {
                guard session.hasMedia else { return .ignored }
                Task { await session.toggleEnhance() }
                return .handled
            }
            .onKeyPress(keys: [KeyEquivalent("y")], phases: [.down, .repeat]) { press in
                guard session.hasMedia else { return .ignored }
                if press.phase == .down {
                    Task { await session.beginSceneToneCompare() }
                }
                return .handled
            }
            .onKeyPress(keys: [KeyEquivalent("y")], phases: .up) { _ in
                guard session.sceneToneComparing else { return .ignored }
                Task { await session.endSceneToneCompare() }
                return .handled
            }
            .onKeyPress("[") {
                guard session.canChangeSpeed else { return .ignored }
                Task { await session.cycleSpeed(forward: false) }
                return .handled
            }
            .onKeyPress("]") {
                guard session.canChangeSpeed else { return .ignored }
                Task { await session.cycleSpeed(forward: true) }
                return .handled
            }
            .onKeyPress(",") {
                guard session.canSeek else { return .ignored }
                Task { await session.frameStep(forward: false) }
                return .handled
            }
            .onKeyPress(".") {
                guard session.canSeek else { return .ignored }
                Task { await session.frameStep(forward: true) }
                return .handled
            }
            .onKeyPress(keys: [.leftArrow], phases: .down) { press in
                guard session.canSeek else { return .ignored }
                Task { await session.seekRelative(-seekDelta(press)) }
                return .handled
            }
            .onKeyPress(keys: [.rightArrow], phases: .down) { press in
                guard session.canSeek else { return .ignored }
                Task { await session.seekRelative(seekDelta(press)) }
                return .handled
            }
            .onKeyPress(.upArrow) {
                guard session.canMute else { return .ignored }
                Task { await session.adjustVolume(5) }
                return .handled
            }
            .onKeyPress(.downArrow) {
                guard session.canMute else { return .ignored }
                Task { await session.adjustVolume(-5) }
                return .handled
            }
            .onKeyPress(.home) {
                guard session.canSeek else { return .ignored }
                Task { await session.seekToStart() }
                return .handled
            }
            .onKeyPress(.end) {
                guard session.canSeek else { return .ignored }
                Task { await session.seekToEnd() }
                return .handled
            }
            .modifier(FullscreenKeyBridge())
    }

    private func seekDelta(_ press: KeyPress) -> Double {
        if press.modifiers.contains(.shift) { return session.settings.seekFine }
        if press.modifiers.contains(.command) || press.modifiers.contains(.control) {
            return session.settings.seekLarge
        }
        return session.settings.seekStep
    }
}

extension View {
    func playerHotkeys() -> some View {
        modifier(PlayerHotkeys())
    }
}
