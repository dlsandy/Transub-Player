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
    @Published var onSubtitleArtifact: ((String) -> Void)?

    private var process: Process?
    private var processId: Int32 = 0
    private var stdin: FileHandle?
    private var stdoutHandle: FileHandle?
    private var lineBuffer = Data()

    func ensureStarted() throws {
        if process?.isRunning == true { return }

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
        FileManager.default.createFile(atPath: logURL.path, contents: nil)
        if let errHandle = try? FileHandle(forWritingTo: logURL) {
            _ = try? errHandle.seekToEnd()
            proc.standardError = errHandle
        } else {
            proc.standardError = FileHandle.nullDevice
        }
        try proc.run()
        process = proc
        processId = proc.processIdentifier
        ProcessRegistry.register(processId)
        stdin = inPipe.fileHandleForWriting
        isRunning = true
        statusLine = "Engine starting…"
        lineBuffer = Data()

        let out = outPipe.fileHandleForReading
        stdoutHandle = out
        // readabilityHandler runs off the main thread — never block MainActor with availableData.
        out.readabilityHandler = { [weak self] handle in
            let chunk = handle.availableData
            if chunk.isEmpty {
                handle.readabilityHandler = nil
                Task { @MainActor in
                    self?.isRunning = false
                    if self?.statusLine == "Engine starting…" {
                        self?.statusLine = "Engine exited"
                    }
                }
                return
            }
            Task { @MainActor in
                self?.ingest(chunk)
            }
        }
    }

    func ping() async -> Bool {
        do {
            try ensureStarted()
            try send(["op": "ping"])
            try await Task.sleep(nanoseconds: 250_000_000)
            return lastEvent?.op == "pong" || lastEvent?.op == "ready" || isRunning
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
        llmBaseUrl: String? = nil
    ) async throws {
        try ensureStarted()
        mediaPath = media
        degradedReason = nil
        srcFrontier = nil
        zhFrontier = nil
        sourceSrtPath = nil
        zhSrtPath = nil
        dualSrtPath = nil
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
        try send(payload)
        statusLine = "Opened · waiting for Engine"
    }

    func configure(dataRoot: String? = nil, llmBaseUrl: String? = nil) async throws {
        try ensureStarted()
        var payload: [String: Any] = ["op": "configure"]
        if let dataRoot { payload["data_root"] = dataRoot }
        if let llmBaseUrl { payload["llm_base_url"] = llmBaseUrl }
        try send(payload)
    }

    func downloadAsrModel() async throws {
        try ensureStarted()
        try send(["op": "download_model", "kind": "asr"])
        statusLine = "Downloading ASR model…"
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
            llmBaseUrl: settings.llmBaseUrl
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
    }

    func shutdown() async {
        stdoutHandle?.readabilityHandler = nil
        stdoutHandle = nil
        if process?.isRunning == true {
            try? send(["op": "shutdown"])
            try? await Task.sleep(nanoseconds: 200_000_000)
        }
        let pid = processId
        if let proc = process, proc.isRunning {
            proc.terminate()
            // Wait off the cooperative main loop without busy-spinning UI.
            await Task.detached {
                proc.waitUntilExit()
            }.value
        }
        if pid > 1 {
            ChildProcessJanitor.terminate(pid: pid, name: "TransubPlayer.Engine")
            ProcessRegistry.unregister(pid)
        }
        process = nil
        processId = 0
        stdin = nil
        isRunning = false
        statusLine = "Engine stopped"
    }

    func reportFailure(_ message: String) {
        statusLine = message
    }

    private func ingest(_ chunk: Data) {
        lineBuffer.append(chunk)
        while let range = lineBuffer.range(of: Data([0x0A])) {
            let lineData = lineBuffer.subdata(in: lineBuffer.startIndex..<range.lowerBound)
            lineBuffer.removeSubrange(lineBuffer.startIndex..<range.upperBound)
            guard let line = String(data: lineData, encoding: .utf8),
                  let event = EngineEvent.parse(line: line) else { continue }
            apply(event)
        }
    }

    private func apply(_ event: EngineEvent) {
        lastEvent = event
        switch event.op {
        case "ready":
            let ver = event.version.map { "v\($0)" } ?? ""
            statusLine = "Engine ready \(ver)".trimmingCharacters(in: .whitespaces)
        case "pong":
            statusLine = "Engine pong"
        case "status":
            if let text = event.text {
                if text.hasPrefix("downloading_asr_model") {
                    statusLine = text.replacingOccurrences(of: "downloading_asr_model", with: "Downloading ASR")
                } else if text.hasPrefix("download_retry") {
                    statusLine = "Downloading ASR · retry " + text.replacingOccurrences(of: "download_retry:", with: "")
                } else if text == "asr_model_ready" {
                    statusLine = "ASR model ready"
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
            srcFrontier = event.seconds
            if let path = event.path {
                sourceSrtPath = path
                if let dual = SubtitleTrackResolver.dualSibling(ofSource: path),
                   FileManager.default.fileExists(atPath: dual) {
                    dualSrtPath = dual
                }
                onSubtitleArtifact?(path)
            }
            if let s = event.seconds {
                statusLine = String(format: "Source coverage · %.1fs", s)
            }
        case "zh_frontier":
            zhFrontier = event.seconds
            if let path = event.path {
                zhSrtPath = path
                if let dual = SubtitleTrackResolver.dualSibling(ofTranslated: path),
                   FileManager.default.fileExists(atPath: dual) {
                    dualSrtPath = dual
                }
                onSubtitleArtifact?(path)
            }
            if let s = event.seconds {
                statusLine = String(format: "Translation coverage · %.1fs", s)
            }
        case "done":
            if let path = event.path {
                sourceSrtPath = path
                if let dual = SubtitleTrackResolver.dualSibling(ofSource: path),
                   FileManager.default.fileExists(atPath: dual) {
                    dualSrtPath = dual
                }
                onSubtitleArtifact?(path)
            }
            statusLine = "Done · \(event.media ?? mediaPath ?? "")"
        case "degraded":
            degradedReason = event.reason
            statusLine = "Degraded · \(event.reason ?? "unknown")"
        case "need_model":
            let label = [event.kind, event.id].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " ")
            statusLine = "Need model · \(label.isEmpty ? (event.message ?? "weights") : label)"
        case "error":
            statusLine = "Error · \(event.message ?? "unknown")"
        default:
            statusLine = event.op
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
