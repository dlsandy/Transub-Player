import Foundation

/// NDJSON client for TransubPlayer.Engine (docs/player-engine-protocol.md).
@MainActor
final class EngineClient: ObservableObject {
    @Published private(set) var isRunning = false
    @Published private(set) var lastEvent: EngineEvent?
    @Published private(set) var statusLine = "Engine idle"
    @Published private(set) var mediaPath: String?
    @Published private(set) var srcFrontier: Double?
    @Published private(set) var zhFrontier: Double?
    @Published private(set) var degradedReason: String?
    @Published private(set) var sourceSrtPath: String?
    @Published private(set) var zhSrtPath: String?
    /// Dual preview path derived from Engine artifacts (Core PreviewLayout sibling rule).
    @Published private(set) var dualSrtPath: String?
    /// Last managed / reported MT base (`…/v1`) from Engine `mt_ready`.
    @Published private(set) var llmBaseUrl: String?
    @Published var onSubtitleArtifact: ((String) -> Void)?
    /// Fired when Engine asks for missing weights (`need_model`). Args: kind, id.
    var onNeedModel: ((String, String?) -> Void)?
    /// ASR / translation model download progress for Settings and the wait card.
    @Published private(set) var modelDownloads = ModelDownloadBoard()

    private var process: Process?
    private var processId: Int32 = 0
    private var stdin: FileHandle?
    private var stdoutHandle: FileHandle?
    private var lineBuffer = Data()
    /// Coalesce readabilityHandler bursts so ASR frontiers do not spawn one MainActor Task each.
    private var pendingStdout = Data()
    private var stdoutFlushScheduled = false
    /// Throttle frontier → UI / subtitle-reload pressure during ASR/MT.
    private var lastSrcFrontierPublish = 0.0
    private var lastZhFrontierPublish = 0.0
    private var lastArtifactNotifyAt = Date.distantPast
    private var lastArtifactPath: String?

    func ensureStarted() throws {
        if process?.isRunning == true { return }
        reapExitedProcess()

        let engineURL = resolveEngineURL()
        guard FileManager.default.isExecutableFile(atPath: engineURL.path)
                || FileManager.default.fileExists(atPath: engineURL.path) else {
            throw EngineClientError.engineMissing(engineURL.path)
        }

        let proc = Process()
        proc.executableURL = engineURL
        proc.currentDirectoryURL = engineURL.deletingLastPathComponent()
        let inPipe = Pipe()
        let outPipe = Pipe()
        proc.standardInput = inPipe
        proc.standardOutput = outPipe
        // Tee stderr to a log file (unread Pipe fills and stalls the engine under ASR).
        let logDir = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Logs/TransubPlayer", isDirectory: true)
        try? FileManager.default.createDirectory(at: logDir, withIntermediateDirectories: true)
        let logURL = logDir.appendingPathComponent("engine-stderr.log")
        if let size = (try? FileManager.default.attributesOfItem(atPath: logURL.path)[.size] as? NSNumber)?.int64Value,
           size > 2_000_000 {
            try? Data().write(to: logURL)
        }
        if !FileManager.default.fileExists(atPath: logURL.path) {
            FileManager.default.createFile(atPath: logURL.path, contents: nil)
        }
        if let errHandle = try? FileHandle(forWritingTo: logURL) {
            _ = try? errHandle.seekToEnd()
            proc.standardError = errHandle
        } else {
            proc.standardError = FileHandle.nullDevice
        }
        try proc.run()
        // Own process group so hard-kill covers wav-extract mpv children.
        setpgid(proc.processIdentifier, proc.processIdentifier)
        process = proc
        processId = proc.processIdentifier
        ProcessRegistry.register(processId)
        stdin = inPipe.fileHandleForWriting
        isRunning = true
        statusLine = "Engine starting…"
        lineBuffer = Data()
        pendingStdout.removeAll(keepingCapacity: true)
        stdoutFlushScheduled = false

        let out = outPipe.fileHandleForReading
        stdoutHandle = out
        let startedPid = processId
        // readabilityHandler runs off the main thread — never block MainActor with availableData.
        out.readabilityHandler = { [weak self] handle in
            let chunk = handle.availableData
            if chunk.isEmpty {
                handle.readabilityHandler = nil
                DispatchQueue.main.async {
                    self?.handleStdoutEOF(expectedPid: startedPid)
                }
                return
            }
            DispatchQueue.main.async {
                self?.enqueueStdout(chunk, expectedPid: startedPid)
            }
        }
    }

    private func enqueueStdout(_ chunk: Data, expectedPid: Int32) {
        guard processId == expectedPid else { return }
        pendingStdout.append(chunk)
        guard !stdoutFlushScheduled else { return }
        stdoutFlushScheduled = true
        DispatchQueue.main.async { [weak self] in
            self?.flushPendingStdout(expectedPid: expectedPid)
        }
    }

    private func flushPendingStdout(expectedPid: Int32) {
        stdoutFlushScheduled = false
        guard processId == expectedPid else {
            pendingStdout.removeAll(keepingCapacity: false)
            return
        }
        let chunk = pendingStdout
        pendingStdout.removeAll(keepingCapacity: true)
        guard !chunk.isEmpty else { return }
        ingest(chunk)
    }

    private func handleStdoutEOF(expectedPid: Int32) {
        guard processId == expectedPid else { return }
        let asrActive = modelDownloads.asr.isActive
        let mtActive = modelDownloads.mt.isActive
        reapExitedProcess()
        if asrActive {
            modelDownloads.failAsr("识别引擎已退出，下载中断")
        }
        if mtActive {
            modelDownloads.failMt("识别引擎已退出，下载中断")
        }
        if asrActive || mtActive {
            statusLine = modelDownloads.asr.isFailed
                ? modelDownloads.asr.statusText
                : modelDownloads.mt.statusText
        } else if statusLine == "Engine starting…" {
            statusLine = "Engine exited"
        }
        isRunning = false
    }

    private func reapExitedProcess() {
        stdoutHandle?.readabilityHandler = nil
        stdoutHandle = nil
        let pid = processId
        let proc = process
        process = nil
        processId = 0
        stdin = nil
        lineBuffer = Data()
        pendingStdout.removeAll(keepingCapacity: false)
        stdoutFlushScheduled = false
        isRunning = false
        if pid > 1 {
            ProcessRegistry.unregister(pid)
        }
        guard let proc else { return }
        // Stdout EOF while the process is still alive used to drop the handle and orphan it.
        if proc.isRunning {
            proc.terminate()
        }
        Task.detached {
            proc.waitUntilExit()
        }
    }

    func ping() async -> Bool {
        do {
            try ensureStarted()
            try send(["op": "ping"])
            try await Task.sleep(nanoseconds: 250_000_000)
            return lastEvent?.op == "pong" || lastEvent?.op == "ready"
        } catch {
            statusLine = error.localizedDescription
            return false
        }
    }

    func open(
        media: String,
        translate: Bool = true,
        live: Bool = false,
        src: String? = nil,
        tgt: String? = nil,
        startFrom: Double? = nil,
        duration: Double? = nil,
        llmBaseUrl: String? = nil,
        managedMt: Bool? = nil,
        translateModelId: String? = nil
    ) async throws {
        try ensureStarted()
        mediaPath = media
        degradedReason = nil
        srcFrontier = nil
        zhFrontier = nil
        sourceSrtPath = nil
        zhSrtPath = nil
        dualSrtPath = nil
        lastSrcFrontierPublish = 0
        lastZhFrontierPublish = 0
        lastArtifactNotifyAt = .distantPast
        lastArtifactPath = nil
        var payload: [String: Any] = [
            "op": "open",
            "media": media,
            "translate": translate,
            "watch_strategy": "watch_along",
        ]
        if live { payload["live"] = true }
        if let src { payload["src"] = src }
        if let tgt { payload["tgt"] = tgt }
        if let startFrom { payload["start_from"] = startFrom }
        if let duration { payload["duration"] = duration }
        if let llmBaseUrl { payload["llm_base_url"] = llmBaseUrl }
        if let managedMt { payload["managed_mt"] = managedMt }
        if let translateModelId { payload["translate_model_id"] = ManagedMtModels.normalize(translateModelId) }
        try send(payload)
        statusLine = "Opened · waiting for Engine"
    }

    func configure(
        dataRoot: String? = nil,
        llmBaseUrl: String? = nil,
        managedMt: Bool? = nil,
        translateModelId: String? = nil
    ) async throws {
        try ensureStarted()
        var payload: [String: Any] = ["op": "configure"]
        if let dataRoot { payload["data_root"] = dataRoot }
        if let llmBaseUrl { payload["llm_base_url"] = llmBaseUrl }
        if let managedMt { payload["managed_mt"] = managedMt }
        if let translateModelId { payload["translate_model_id"] = ManagedMtModels.normalize(translateModelId) }
        try send(payload)
    }

    func downloadAsrModel() async throws {
        modelDownloads.beginAsr()
        do {
            try ensureStarted()
            try send(["op": "download_model", "kind": "asr"])
            statusLine = modelDownloads.asr.statusText
        } catch {
            modelDownloads.failAsr(error.localizedDescription)
            statusLine = modelDownloads.asr.statusText
            throw error
        }
    }

    func downloadMtRuntime(modelId: String) async throws {
        let id = ManagedMtModels.normalize(modelId)
        modelDownloads.beginMt(label: ManagedMtModels.spec(for: id).label)
        do {
            try ensureStarted()
            try send(["op": "download_model", "kind": "mt", "id": id, "translate_model_id": id])
            statusLine = modelDownloads.mt.statusText
        } catch {
            modelDownloads.failMt(error.localizedDescription)
            statusLine = modelDownloads.mt.statusText
            throw error
        }
    }

    func ensureMt(
        llmBaseUrl: String? = nil,
        managedMt: Bool = true,
        translateModelId: String? = nil
    ) async throws {
        try ensureStarted()
        var payload: [String: Any] = ["op": "ensure_mt", "managed_mt": managedMt]
        if let llmBaseUrl { payload["llm_base_url"] = llmBaseUrl }
        if let translateModelId {
            let id = ManagedMtModels.normalize(translateModelId)
            payload["translate_model_id"] = id
            payload["id"] = id
        }
        try send(payload)
        statusLine = "Starting managed MT…"
    }

    func restartFromPlayhead(position: Double, settings: MacPlayerSettings, duration: Double? = nil) async throws {
        guard let media = mediaPath else { return }
        try await open(
            media: media,
            translate: settings.translateEnabled,
            src: settings.sourceLang,
            tgt: settings.translateTarget,
            startFrom: position,
            duration: duration,
            llmBaseUrl: llmBaseUrl ?? ManagedMt.v1Url,
            managedMt: true,
            translateModelId: settings.translateModelId
        )
    }

    func seek(position: Double) async throws {
        try ensureStarted()
        try send(["op": "seek", "position": position])
    }

    func cancel() async throws {
        try ensureStarted()
        try send(["op": "cancel"])
        mediaPath = nil
        srcFrontier = nil
        zhFrontier = nil
        sourceSrtPath = nil
        zhSrtPath = nil
        dualSrtPath = nil
    }

    func shutdown() async {
        stdoutHandle?.readabilityHandler = nil
        stdoutHandle = nil
        let pid = processId
        if process?.isRunning == true {
            try? send(["op": "shutdown"])
            try? await Task.sleep(nanoseconds: 250_000_000)
        }
        // Kill the process group while we still know this pid is our engine (wav/llama children).
        if pid > 1 {
            await Task.detached {
                ChildProcessJanitor.terminateGroup(pid: pid)
            }.value
        }
        if let proc = process, proc.isRunning {
            proc.terminate()
            await Task.detached {
                proc.waitUntilExit()
            }.value
        }
        // Only hard-kill if still alive after wait — avoid signaling a reused PID.
        if pid > 1, kill(pid, 0) == 0 {
            await Task.detached {
                ChildProcessJanitor.terminate(pid: pid, name: "TransubPlayer.Engine")
            }.value
        }
        if pid > 1 {
            ProcessRegistry.unregister(pid)
        }
        process = nil
        processId = 0
        stdin = nil
        lineBuffer = Data()
        pendingStdout.removeAll(keepingCapacity: false)
        stdoutFlushScheduled = false
        isRunning = false
        statusLine = "Engine stopped"
    }

    func reportFailure(_ message: String) {
        statusLine = message
    }

    func clearDegraded() {
        degradedReason = nil
    }

    private func ingest(_ chunk: Data) {
        lineBuffer.append(chunk)
        if lineBuffer.count > 1_000_000 {
            lineBuffer.removeAll(keepingCapacity: false)
            return
        }
        while let range = lineBuffer.range(of: Data([0x0A])) {
            let lineData = lineBuffer.subdata(in: lineBuffer.startIndex..<range.lowerBound)
            lineBuffer.removeSubrange(lineBuffer.startIndex..<range.upperBound)
            guard let line = String(data: lineData, encoding: .utf8),
                  let event = EngineEvent.parse(line: line) else { continue }
            apply(event)
        }
    }

    private func apply(_ event: EngineEvent) {
        // Drop job events from the previous media. cancel() nils mediaPath before the
        // next open, and late frontiers would otherwise attach the old SRT.
        // Events with no media (download errors, pings) still apply.
        if Self.isMediaScoped(event.op),
           let eventMedia = event.media, !eventMedia.isEmpty,
           mediaPath == nil || eventMedia != mediaPath {
            return
        }
        let isFrontier = event.op == "src_frontier" || event.op == "zh_frontier"
        // Frontiers are high-frequency — skip lastEvent / download-board churn.
        if !isFrontier {
            lastEvent = event
            let mtWasReady = modelDownloads.mt.isReady
            modelDownloads.apply(event)
            if !mtWasReady, modelDownloads.mt.isReady {
                ManagedMtModels.invalidateInstallCache()
            }
        }
        switch event.op {
        case "ready":
            let ver = event.version.map { "v\($0)" } ?? ""
            statusLine = "Engine ready \(ver)".trimmingCharacters(in: .whitespaces)
        case "pong":
            statusLine = "Engine pong"
        case "status":
            if let url = event.llmBaseUrl, !url.isEmpty {
                llmBaseUrl = url
            }
            if let pretty = modelDownloads.progressStatusLine {
                statusLine = pretty
            } else if let text = event.text {
                if text.hasPrefix("mt_ready") || text == "mt_ready" {
                    degradedReason = nil
                    statusLine = text
                } else if text.hasPrefix("downloading_asr_model") {
                    statusLine = text.replacingOccurrences(of: "downloading_asr_model", with: "Downloading ASR")
                } else if text.hasPrefix("downloading_mt_runtime") {
                    statusLine = text.replacingOccurrences(of: "downloading_mt_runtime", with: "Downloading llama-server")
                } else if text.hasPrefix("downloading_mt_gguf") {
                    statusLine = text.replacingOccurrences(of: "downloading_mt_gguf", with: "Downloading TranslateGemma")
                } else if text.hasPrefix("download_retry") || text.hasPrefix("retry:") {
                    statusLine = "Download retry · " + text.replacingOccurrences(of: "download_retry:", with: "")
                        .replacingOccurrences(of: "retry:", with: "")
                } else if text == "asr_model_ready" {
                    statusLine = "ASR model ready"
                } else if text == "mt_runtime_ready" {
                    statusLine = "MT runtime ready"
                } else {
                    statusLine = text
                }
            } else {
                statusLine = "status"
            }
            if event.text == "cancelled" || event.text == "shutdown" {
                mediaPath = event.text == "shutdown" ? nil : mediaPath
            }
        case "src_frontier":
            applySrcFrontier(event)
        case "zh_frontier":
            applyZhFrontier(event)
        case "done":
            if let path = event.path {
                sourceSrtPath = path
                if let dual = SubtitleTrackResolver.dualSibling(ofSource: path),
                   FileManager.default.fileExists(atPath: dual) {
                    dualSrtPath = dual
                }
                notifySubtitleArtifact(path, force: true)
            }
            statusLine = "Done · \(event.media ?? mediaPath ?? "")"
        case "degraded":
            degradedReason = event.reason
            let hint = event.path.map { " · \($0)" } ?? ""
            statusLine = "Degraded · \(event.reason ?? "unknown")\(hint)"
        case "need_model":
            let kind = (event.kind ?? "").lowercased()
            let label = [event.kind, event.id].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " ")
            statusLine = "Need model · \(label.isEmpty ? (event.message ?? "weights") : label)"
            onNeedModel?(kind.isEmpty ? "asr" : kind, event.id)
        case "error":
            if let pretty = modelDownloads.progressStatusLine {
                statusLine = pretty
            } else {
                statusLine = "Error · \(event.message ?? "unknown")"
            }
        default:
            statusLine = event.op
        }
    }

    private func applySrcFrontier(_ event: EngineEvent) {
        let seconds = event.seconds ?? 0
        let advanced = seconds - lastSrcFrontierPublish >= 1.0 || srcFrontier == nil
        // Only publish when coverage moved ≥1s — avoids SwiftUI invalidating chrome every window.
        if advanced {
            lastSrcFrontierPublish = seconds
            srcFrontier = event.seconds
            if let s = event.seconds {
                statusLine = String(format: "Source coverage · %.0fs", s)
            }
        }
        if let path = event.path {
            if sourceSrtPath != path { sourceSrtPath = path }
            if dualSrtPath == nil,
               let dual = SubtitleTrackResolver.dualSibling(ofSource: path),
               FileManager.default.fileExists(atPath: dual) {
                dualSrtPath = dual
            }
            notifySubtitleArtifact(path, force: false)
        }
    }

    private func applyZhFrontier(_ event: EngineEvent) {
        let seconds = event.seconds ?? 0
        let advanced = seconds - lastZhFrontierPublish >= 1.0 || zhFrontier == nil
        if advanced {
            lastZhFrontierPublish = seconds
            zhFrontier = event.seconds
            if let s = event.seconds {
                statusLine = String(format: "Translation coverage · %.0fs", s)
            }
        }
        if let path = event.path {
            if zhSrtPath != path { zhSrtPath = path }
            if dualSrtPath == nil,
               let dual = SubtitleTrackResolver.dualSibling(ofTranslated: path),
               FileManager.default.fileExists(atPath: dual) {
                dualSrtPath = dual
            }
            notifySubtitleArtifact(path, force: false)
        }
    }

    private func notifySubtitleArtifact(_ path: String, force: Bool) {
        let now = Date()
        if !force {
            if path == lastArtifactPath, now.timeIntervalSince(lastArtifactNotifyAt) < 1.0 {
                return
            }
        }
        lastArtifactPath = path
        lastArtifactNotifyAt = now
        onSubtitleArtifact?(path)
    }

    private static func isMediaScoped(_ op: String) -> Bool {
        switch op {
        case "src_frontier", "zh_frontier", "done", "error", "degraded":
            return true
        default:
            return false
        }
    }

    private func send(_ obj: [String: Any]) throws {
        guard let stdin else { throw EngineClientError.notStarted }
        let data = try JSONSerialization.data(withJSONObject: obj)
        var line = data
        line.append(contentsOf: "\n".utf8)
        try stdin.write(contentsOf: line)
    }

    private func resolveEngineURL() -> URL {
        let name = "TransubPlayer.Engine"
        let fm = FileManager.default
        var candidates: [URL] = []

        if let aux = Bundle.main.url(forAuxiliaryExecutable: name) {
            candidates.append(aux)
        }
        // Contents/MacOS next to the shell (dev .app / packed .app).
        candidates.append(
            Bundle.main.bundleURL
                .appendingPathComponent("Contents/MacOS/\(name)", isDirectory: false)
        )
        // Sibling of the running executable (swift run / staged bin).
        let argv0 = URL(fileURLWithPath: CommandLine.arguments[0]).resolvingSymlinksInPath()
        candidates.append(argv0.deletingLastPathComponent().appendingPathComponent(name))
        if let res = Bundle.main.resourceURL?.appendingPathComponent("engine/\(name)") {
            candidates.append(res)
        }
        // Last resort: cwd (often "/" under `open .app` — keep for CLI).
        candidates.append(URL(fileURLWithPath: fm.currentDirectoryPath).appendingPathComponent(name))

        for url in candidates {
            if fm.isExecutableFile(atPath: url.path) || fm.fileExists(atPath: url.path) {
                return url
            }
        }
        return candidates.first ?? URL(fileURLWithPath: "/tmp/\(name)")
    }
}

enum EngineClientError: LocalizedError {
    case notStarted
    case engineMissing(String)

    var errorDescription: String? {
        switch self {
        case .notStarted:
            return "Engine stdin not open"
        case .engineMissing(let path):
            return "TransubPlayer.Engine not found at \(path) — run apps/TransubPlayerMac/dev-run.sh"
        }
    }
}
