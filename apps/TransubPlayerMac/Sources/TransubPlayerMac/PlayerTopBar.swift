import SwiftUI

/// Hover title strip — media name + quiet coverage status.
struct PlayerTopBar: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @EnvironmentObject private var mpv: MpvPlayer

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(CinemaTheme.text)
                    .lineLimit(1)
                Text(statusLine)
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(CinemaTheme.muted)
                    .lineLimit(1)
                    .help(engine.statusLine)
            }
            Spacer(minLength: 12)
            coverageBadge
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 10)
        .background {
            Rectangle()
                .fill(.ultraThinMaterial)
                .overlay(CinemaTheme.surface.opacity(0.45))
                .ignoresSafeArea(edges: .top)
        }
    }

    private var title: String {
        if let path = mpv.mediaPath, !path.isEmpty {
            if path.contains("://") { return path }
            return URL(fileURLWithPath: path).lastPathComponent
        }
        return "Transub Player"
    }

    /// Prefer session chrome text; fall back to Engine status so need_model / errors aren't invisible.
    private var statusLine: String {
        let s = session.statusText.trimmingCharacters(in: .whitespacesAndNewlines)
        let e = engine.statusLine.trimmingCharacters(in: .whitespacesAndNewlines)
        if e.lowercased().contains("need model") || e.lowercased().hasPrefix("error") {
            return e
        }
        if s.isEmpty { return e.isEmpty ? " " : e }
        return s
    }

    private var coverageBadge: some View {
        HStack(spacing: 8) {
            statusDot
            if let src = engine.srcFrontier {
                Label(String(format: "%.0fs", src), systemImage: "text.bubble")
                    .labelStyle(.titleAndIcon)
                    .font(.system(size: 11, weight: .medium, design: .monospaced))
                    .foregroundStyle(CinemaTheme.success)
                    .help("原文覆盖进度")
            }
            if let zh = engine.zhFrontier {
                Label(String(format: "%.0fs", zh), systemImage: "character.bubble")
                    .labelStyle(.titleAndIcon)
                    .font(.system(size: 11, weight: .medium, design: .monospaced))
                    .foregroundStyle(CinemaTheme.accent)
                    .help("译文覆盖进度")
            } else if session.settings.translateEnabled, engine.degradedReason != nil {
                Image(systemName: "exclamationmark.triangle.fill")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.orange)
                    .help("翻译未就绪：打开设置 → 翻译模型，安装/启动本地运行时")
            }
            if session.lan.isRunning {
                Image(systemName: "wifi")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(CinemaTheme.accent)
                    .help(session.lan.urlText.isEmpty ? "局域网分享中" : session.lan.urlText)
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .background(CinemaTheme.surfaceRaised.opacity(0.65), in: Capsule())
    }

    private var statusDot: some View {
        Circle()
            .fill(engine.isRunning ? CinemaTheme.success : CinemaTheme.warn)
            .frame(width: 7, height: 7)
            .help(engine.isRunning ? "引擎运行中" : "引擎未运行")
    }
}
