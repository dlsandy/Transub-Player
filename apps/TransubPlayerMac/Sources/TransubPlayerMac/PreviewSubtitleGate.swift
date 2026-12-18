import Foundation

/// Windows-inspired live-subtitle gate — **no SRT parse on the main actor**.
///
/// Mac renders libmpv on the AppKit main thread. Reading/parsing a growing SRT
/// (or scanning thousands of cue starts) on every playhead tick was starving
/// `draw` and, under advanced-control, hard-freezing against `sub-reload`.
///
/// Policy: attach once, then coalesce `sub-reload` to at most once every 3s.
@MainActor
final class PreviewSubtitleGate {
    private let minForceGap: TimeInterval = 3.0

    private var coalesceTask: Task<Void, Never>?
    private var lastForceAt = Date.distantPast
    private var pendingPath: String?
    private var generation = 0

    private(set) var loadedPath: String?

    var applySubtitle: (String, Bool) async -> Void = { _, _ in }

    func reset() {
        generation &+= 1
        coalesceTask?.cancel()
        coalesceTask = nil
        pendingPath = nil
        loadedPath = nil
        lastForceAt = .distantPast
    }

    /// Engine wrote/updated a preview SRT.
    func noteArtifact(path: String) {
        pendingPath = path
        if loadedPath != path {
            // First attach — must sub-add. Do not parse the file here.
            let gen = generation
            Task { [weak self] in
                guard let self, self.generation == gen else { return }
                await self.applySubtitle(path, true)
                self.loadedPath = path
                self.lastForceAt = Date()
            }
            return
        }
        scheduleCoalescedReload()
    }

    /// Playhead tick — intentionally empty (no disk I/O / parse on main).
    func onPlaybackPosition(_ pos: Double) {
        _ = pos
    }

    /// Seek / mode switch — force reload now.
    func flushNow(path: String?) async {
        coalesceTask?.cancel()
        coalesceTask = nil
        guard let path, FileManager.default.fileExists(atPath: path) else { return }
        await applySubtitle(path, true)
        loadedPath = path
        pendingPath = path
        lastForceAt = Date()
    }

    private func scheduleCoalescedReload() {
        if coalesceTask != nil { return }
        let gap = Date().timeIntervalSince(lastForceAt)
        let wait = gap >= minForceGap ? 0.05 : max(0.05, minForceGap - gap)
        let gen = generation
        coalesceTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(wait * 1_000_000_000))
            guard let self, !Task.isCancelled, self.generation == gen else { return }
            self.coalesceTask = nil
            guard let path = self.pendingPath else { return }
            await self.applySubtitle(path, true)
            self.loadedPath = path
            self.lastForceAt = Date()
        }
    }
}
