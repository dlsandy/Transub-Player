import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct ContentView: View {
    @EnvironmentObject private var session: PlayerSession
    @EnvironmentObject private var engine: EngineClient
    @EnvironmentObject private var mpv: MpvPlayer
    @Environment(\.scenePhase) private var scenePhase
    @FocusState private var focused: Bool
    @State private var singleClickTask: Task<Void, Never>?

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

            // Always-on right-click (Win VideoArea parity); tap/hover only while media is loaded.
            Color.clear
                .contentShape(Rectangle())
                .overlay {
                    if hasMedia {
                        Color.clear
                            .contentShape(Rectangle())
                            .onTapGesture(count: 2) {
                                singleClickTask?.cancel()
                                singleClickTask = nil
                                guard !PlayerFullscreen.isGeometryTransitioning else { return }
                                session.toggleFullscreen()
                            }
                            .onTapGesture(count: 1) {
                                singleClickTask?.cancel()
                                singleClickTask = Task {
                                    let interval = min(NSEvent.doubleClickInterval, 0.32)
                                    try? await Task.sleep(nanoseconds: UInt64(interval * 1_000_000_000))
                                    guard !Task.isCancelled else { return }
                                    await session.togglePause()
                                    session.bumpChrome()
                                }
                            }
                            .onContinuousHover { phase in
                                if case .active = phase { session.bumpChrome() }
                            }
                    }
                }
                .playerContextMenu()
                .zIndex(1)

            SubtitleWaitOverlay()
                .environmentObject(session)
                .environmentObject(engine)
                .environmentObject(mpv)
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
            session.clearIdleWaitOverlay()
            Task {
                _ = await engine.ping()
                try? await engine.configure(
                    dataRoot: SubtitleTrackResolver.defaultDataRoot().path,
                    llmBaseUrl: engine.llmBaseUrl ?? ManagedMt.v1Url,
                    managedMt: true,
                    translateModelId: session.settings.translateModelId
                )
                // Ping/configure update Engine status — ensure empty home stays idle.
                session.clearIdleWaitOverlay()
            }
            if SetupWizard.shouldShow(session.settings) {
                session.showSetupWizard = true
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
        .sheet(isPresented: $session.showSetupWizard) {
            SetupWizardView()
                .environmentObject(session)
                .environmentObject(session.engine)
        }
        .sheet(isPresented: $session.showSettings) {
            SettingsView()
                .environmentObject(session)
                .environmentObject(session.engine)
        }
        .sheet(isPresented: $session.showPlaylist) {
            PlaylistSheet()
                .environmentObject(session)
        }
        .sheet(isPresented: $session.showOpenUrl) {
            OpenUrlSheet()
                .environmentObject(session)
        }
        .sheet(
            isPresented: $session.showOnlineSubtitlePicker,
            onDismiss: {
                if session.onlinePickContinuation != nil {
                    session.completeOnlineSubtitlePicker(nil)
                }
            }
        ) {
            if let media = session.onlinePickerMediaPath {
                OnlineSubtitlePickerSheet(mediaPath: media) { result in
                    session.completeOnlineSubtitlePicker(result)
                }
                .environmentObject(session)
            }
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
