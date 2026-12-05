import SwiftUI

/// First-run / idle canvas — brand + open CTAs + recent files.
struct PlayerEmptyState: View {
    @EnvironmentObject private var session: PlayerSession
    var onOpen: () -> Void
    var onOpenURL: () -> Void
    var onOpenRecent: (String) -> Void

    var body: some View {
        VStack(spacing: 18) {
            Image(systemName: "play.rectangle.on.rectangle")
                .font(.system(size: 44, weight: .light))
                .foregroundStyle(CinemaTheme.accent.opacity(0.95))
                .symbolRenderingMode(.hierarchical)

            VStack(spacing: 6) {
                Text("Transub Player")
                    .font(.system(size: 28, weight: .semibold, design: .default))
                    .foregroundStyle(CinemaTheme.text)
                Text("拖入或打开影片即可播放；字幕会陆续跟上")
                    .font(.system(size: 14, weight: .medium))
                    .foregroundStyle(CinemaTheme.muted)
            }

            HStack(spacing: 12) {
                Button(action: onOpen) {
                    Label("打开…", systemImage: "folder")
                        .font(.system(size: 13, weight: .semibold))
                        .frame(minHeight: 22)
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.regular)
                .tint(CinemaTheme.accent)
                .keyboardShortcut("o", modifiers: .command)

                Button(action: onOpenURL) {
                    Label("打开链接", systemImage: "link")
                        .font(.system(size: 13, weight: .semibold))
                        .frame(minHeight: 22)
                }
                .buttonStyle(.bordered)
                .controlSize(.regular)
            }
            .padding(.top, 4)

            if !session.recent.items.isEmpty {
                VStack(alignment: .leading, spacing: 8) {
                    Text("最近播放")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(CinemaTheme.muted)
                    ForEach(Array(session.recent.items.prefix(6)), id: \.self) { path in
                        Button {
                            onOpenRecent(path)
                        } label: {
                            HStack(spacing: 8) {
                                Image(systemName: "clock")
                                    .foregroundStyle(CinemaTheme.muted)
                                Text(URL(fileURLWithPath: path).lastPathComponent)
                                    .lineLimit(1)
                                    .foregroundStyle(CinemaTheme.text)
                                Spacer(minLength: 0)
                            }
                            .font(.system(size: 12, weight: .medium))
                            .padding(.vertical, 4)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .frame(maxWidth: 420)
                .padding(.top, 10)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(CinemaTheme.bg.opacity(0.72))
    }
}
