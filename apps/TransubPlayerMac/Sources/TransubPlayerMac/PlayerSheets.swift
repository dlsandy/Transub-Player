import SwiftUI

struct PlaylistSheet: View {
    @EnvironmentObject private var session: PlayerSession

    var body: some View {
        NavigationStack {
            List {
                Section("播放队列") {
                    if session.playlist.items.isEmpty {
                        Text("队列为空")
                            .foregroundStyle(CinemaTheme.muted)
                    }
                    ForEach(Array(session.playlist.items.enumerated()), id: \.offset) { idx, path in
                        Button {
                            session.playlist.activeIndex = idx
                            Task { await session.open(path: path) }
                            session.showPlaylist = false
                        } label: {
                            Label(URL(fileURLWithPath: path).lastPathComponent, systemImage: "film")
                        }
                    }
                    .onDelete { session.playlist.remove(at: $0) }
                }
                Section("收藏") {
                    if session.favorites.items.isEmpty {
                        Text("暂无收藏")
                            .foregroundStyle(CinemaTheme.muted)
                    }
                    ForEach(session.favorites.items, id: \.self) { path in
                        Button {
                            Task { await session.open(path: path) }
                            session.showPlaylist = false
                        } label: {
                            Label(URL(fileURLWithPath: path).lastPathComponent, systemImage: "star.fill")
                        }
                    }
                }
            }
            .navigationTitle("播放列表")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("完成") { session.showPlaylist = false }
                }
                ToolbarItem(placement: .primaryAction) {
                    Button("清空") {
                        session.playlist.clear()
                    }
                    .disabled(!session.canClearPlaylist)
                }
            }
        }
        .frame(width: 420, height: 480)
    }
}

struct OpenUrlSheet: View {
    @EnvironmentObject private var session: PlayerSession
    @FocusState private var focused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("打开链接")
                .font(.system(size: 17, weight: .semibold))
            Text("支持常见网络流地址")
                .font(.system(size: 12))
                .foregroundStyle(CinemaTheme.muted)

            TextField("https://…", text: $session.openUrlText)
                .textFieldStyle(.roundedBorder)
                .focused($focused)
                .onSubmit(open)

            HStack {
                Spacer()
                Button("取消") { session.showOpenUrl = false }
                    .keyboardShortcut(.cancelAction)
                Button("打开") { open() }
                    .buttonStyle(.borderedProminent)
                    .tint(CinemaTheme.accent)
                    .keyboardShortcut(.defaultAction)
                    .disabled(session.openUrlText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 460)
        .onAppear { focused = true }
    }

    private func open() {
        let url = session.openUrlText.trimmingCharacters(in: .whitespacesAndNewlines)
        session.showOpenUrl = false
        guard !url.isEmpty else { return }
        Task { await session.open(path: url) }
    }
}
