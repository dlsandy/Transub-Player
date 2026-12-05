import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct ContentView: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @EnvironmentObject private var mpv: MpvPlayer
    @Environment(\.scenePhase) private var scenePhase
    @FocusState private var focused: Bool

    private var hasMedia: Bool { mpv.mediaPath != nil || engine.mediaPath != nil }

    var body: some View {
        ZStack {
            CinemaTheme.bg.ignoresSafeArea()

            MpvVideoView { view in
                session.onGLReady(view)
            }
            .ignoresSafeArea()

            if !hasMedia {
                PlayerEmptyState(
                    onOpen: openMedia,
                    onOpenURL: { session.showOpenUrl = true },
                    onOpenRecent: { path in Task { await session.open(path: path) } }
                )
                .transition(.opacity)
                .zIndex(2)
            }

            if hasMedia {
                Color.clear
                    .contentShape(Rectangle())
                    .onTapGesture(count: 2) {
                        session.toggleFullscreen()
                    }
                    .onTapGesture(count: 1) {
                        Task { await session.togglePause() }
                        session.bumpChrome()
                    }
                    .onHover { hovering in
                        if hovering { session.bumpChrome() }
                    }
                    .playerContextMenu()
                    .zIndex(1)
            }

            SubtitleWaitOverlay()
                .environmentObject(session)
                .environmentObject(engine)
                .animation(.easeInOut(duration: 0.2), value: session.subtitleWaitPhase.isActive)

            VStack(spacing: 0) {
                if hasMedia {
                    PlayerTopBar()
                        .opacity(session.chromeVisible ? 1 : 0)
                        .allowsHitTesting(session.chromeVisible)
                }
                Spacer(minLength: 0)
                if hasMedia {
                    PlayerTransportBar(onOpen: openMedia)
                        .opacity(session.chromeVisible ? 1 : 0)
                        .allowsHitTesting(session.chromeVisible)
                }
            }
            .zIndex(3)
            .animation(.easeInOut(duration: 0.22), value: session.chromeVisible)
            .animation(.easeInOut(duration: 0.2), value: hasMedia)
        }
        .frame(minWidth: 960, minHeight: 540)
        .focusable()
        .focused($focused)
        .playerHotkeys()
        .onMediaDrop { paths in
            Task { await session.openMany(paths) }
        }
        .onAppear {
            focused = true
            session.showChrome()
            session.applyAlwaysOnTop()
            Task {
                _ = await engine.ping()
                try? await engine.configure(
                    dataRoot: SubtitleTrackResolver.defaultDataRoot().path,
                    llmBaseUrl: session.settings.llmBaseUrl
                )
            }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active {
                focused = true
                session.handleAppActivated()
            } else if phase == .inactive || phase == .background {
                session.noteAppDeactivated()
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            focused = true
            session.handleAppActivated()
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didResignActiveNotification)) { _ in
            session.noteAppDeactivated()
        }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { _ in
            session.showChrome()
            session.applyAlwaysOnTop()
        }
        .onReceive(NotificationCenter.default.publisher(for: .transubOpenMedia)) { _ in
            openMedia()
        }
        .sheet(isPresented: $session.showSettings) {
            SettingsView()
                .environmentObject(session)
        }
        .sheet(isPresented: $session.showPlaylist) {
            PlaylistSheet()
                .environmentObject(session)
        }
        .sheet(isPresented: $session.showOpenUrl) {
            OpenUrlSheet()
                .environmentObject(session)
        }
    }

    private func openMedia() {
        session.showChrome()
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        panel.canChooseFiles = true
        panel.allowedContentTypes = mediaContentTypes
        panel.message = "选择要播放的视频"
        panel.prompt = "打开"
        if let window = NSApp.keyWindow ?? NSApp.windows.first {
            panel.beginSheetModal(for: window) { response in
                guard response == .OK else { return }
                let paths = panel.urls.map(\.path)
                Task { await session.openMany(paths) }
            }
        } else {
            guard panel.runModal() == .OK else { return }
            let paths = panel.urls.map(\.path)
            Task { await session.openMany(paths) }
        }
    }

    private var mediaContentTypes: [UTType] {
        var types: [UTType] = [.audiovisualContent, .movie, .mpeg4Movie, .quickTimeMovie, .mpeg, .video]
        for ext in ["mkv", "webm", "m4v", "ts", "m2ts", "mts", "m3u8", "avi", "flv", "wmv", "rmvb", "asf", "3gp", "ogv"] {
            if let t = UTType(filenameExtension: ext) { types.append(t) }
        }
        return types
    }
}
