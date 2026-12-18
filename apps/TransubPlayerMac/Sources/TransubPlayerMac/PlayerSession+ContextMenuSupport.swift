import AppKit
import Foundation

/// Thin helpers used by the Win-parity player context menu.
@MainActor
extension PlayerSession {
    func toggleSubtitlesVisible() async {
        await mpv.toggleSubtitlesVisible()
        statusText = mpv.subtitlesVisible ? "显示字幕" : "隐藏字幕"
        bumpChrome()
    }

    func adjustSubDelay(_ delta: Double) async {
        await mpv.adjustSubDelay(delta)
        statusText = String(format: "字幕延迟 · %+.1fs", mpv.subDelay)
        bumpChrome()
    }

    func setEnhanceEnabled(_ on: Bool) async {
        guard settings.enhance != on else { return }
        settings.enhance = on
        settings.save()
        await mpv.applyColorGrade(settings.colorGrade, enhance: on)
        statusText = on ? "画质增强 · 开" : "画质增强 · 关"
        bumpChrome()
    }

    func resetColorGrade() async {
        settings.colorGrade = ColorGradeParams()
        settings.save()
        await applyCurrentPicture(mediaPath: mpv.mediaPath)
        statusText = "影调已重置"
        bumpChrome()
    }

    func clearLut() async {
        settings.lutPath = ""
        settings.save()
        await mpv.applyColorGrade(settings.colorGrade, enhance: settings.enhance, lutPath: "")
        statusText = "LUT · 关"
        bumpChrome()
    }

    func applyLutPreset(id: String) async {
        guard let path = LutPresets.path(forId: id) else { return }
        settings.lutPath = path
        settings.save()
        await mpv.applyColorGrade(settings.colorGrade, enhance: settings.enhance, lutPath: path)
        let label = LutPresets.catalog.first { $0.id == id }?.label ?? id
        statusText = "LUT · \(label)"
        bumpChrome()
    }

    func setTranslateModelId(_ raw: String) async {
        let id = ManagedMtModels.normalize(raw)
        guard id != ManagedMtModels.normalize(settings.translateModelId) else { return }
        settings.translateModelId = id
        settings.save()
        statusText = "翻译 · \(ManagedMtModels.spec(for: id).label)"
        bumpChrome()
        if ManagedMtModels.isReady(id) {
            await ensureManagedMt()
        }
    }

    func togglePlaylistPanel() {
        showPlaylist.toggle()
    }

    func toggleAlwaysOnTop() {
        settings.alwaysOnTop.toggle()
        settings.save()
        applyAlwaysOnTop()
        statusText = settings.alwaysOnTop ? "置顶 · 开" : "置顶 · 关"
        bumpChrome()
    }

    func openScreenshotFolder() {
        openFolder(settings.resolvedScreenshotDirectory)
    }

    func openRecordingsFolder() {
        openFolder(MpvPlayer.recordingsDirectory)
    }

    func openMediaFolder() {
        guard let path = mpv.mediaPath, !path.hasPrefix("http") else {
            statusText = "请先打开本地视频"
            bumpChrome()
            return
        }
        let url = URL(fileURLWithPath: path).deletingLastPathComponent()
        openFolder(url)
    }

    func openLutsFolder() {
        openFolder(LutPresets.dir)
    }

    /// Win Transub handoff is Windows-only; Mac opens the product site as fallback.
    func openTransubSite() {
        guard let url = URL(string: "https://www.transub.cc") else { return }
        NSWorkspace.shared.open(url)
        statusText = "已打开 Transub 官网"
        bumpChrome()
    }

    private func openFolder(_ url: URL) {
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        NSWorkspace.shared.open(url)
    }
}
