import SwiftUI

/// Dimmed card over video — Windows Opening / WaitZh parity.
struct SubtitleWaitOverlay: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @EnvironmentObject private var mpv: MpvPlayer

    var body: some View {
        let phase = session.subtitleWaitPhase
        let hasMedia = mpv.mediaPath != nil || engine.mediaPath != nil
        let track = engine.modelDownloads.foreground
        let showMeter = track?.isActive == true && isDownloading(phase)
        // Empty home must never show wait card. openInFlight covers the brief pre-loadFile gap.
        if phase.isActive, hasMedia || session.isOpeningMedia {
            ZStack {
                Color.black.opacity(0.45)
                    .ignoresSafeArea()
                    .allowsHitTesting(true)

                VStack(spacing: 14) {
                    if showMeter, let fraction = track?.fraction {
                        ProgressView(value: fraction)
                            .progressViewStyle(.linear)
                            .tint(CinemaTheme.accent)
                            .frame(width: 240)
                    } else {
                        ProgressView()
                            .controlSize(.regular)
                            .tint(CinemaTheme.accent)
                    }

                    Text(showMeter ? (track?.title ?? phase.title) : phase.title)
                        .font(.system(size: 17, weight: .semibold))
                        .foregroundStyle(CinemaTheme.text)
                        .multilineTextAlignment(.center)

                    let detail = showMeter ? (track?.overlayDetail ?? "") : phase.detail
                    if !detail.isEmpty {
                        Text(detail)
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(CinemaTheme.muted)
                            .multilineTextAlignment(.center)
                            .monospacedDigit()
                    }

                    Text(phase.hint)
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(CinemaTheme.muted.opacity(0.9))
                        .multilineTextAlignment(.center)

                    HStack(spacing: 10) {
                        if case .failed = phase {
                            Button("重试下载") {
                                Task { await session.retryRuntimeDownload() }
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(CinemaTheme.accent)

                            Button("打开设置") {
                                session.showSettings = true
                            }
                            .buttonStyle(.bordered)
                        } else {
                            Button("不等了，立即播放") {
                                session.skipSubtitleWait()
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(CinemaTheme.accent)
                            .keyboardShortcut(.space, modifiers: [])
                        }
                    }
                    .padding(.top, 4)
                }
                .padding(.horizontal, 28)
                .padding(.vertical, 22)
                .frame(maxWidth: 420)
                .background {
                    RoundedRectangle(cornerRadius: 14, style: .continuous)
                        .fill(.ultraThinMaterial)
                        .overlay(
                            RoundedRectangle(cornerRadius: 14, style: .continuous)
                                .fill(CinemaTheme.surface.opacity(0.72))
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 14, style: .continuous)
                                .stroke(CinemaTheme.line.opacity(0.7), lineWidth: 1)
                        )
                }
                .shadow(color: .black.opacity(0.35), radius: 24, y: 10)
            }
            .transition(.opacity)
            .zIndex(20)
        }
    }

    private func isDownloading(_ phase: SubtitleWaitPhase) -> Bool {
        if case .downloadingModel = phase { return true }
        return false
    }
}
