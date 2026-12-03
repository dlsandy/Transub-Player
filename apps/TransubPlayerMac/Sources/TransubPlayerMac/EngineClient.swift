import Foundation

/// NDJSON client for TransubPlayer.Engine (docs/player-engine-protocol.md).
@MainActor
final class EngineClient: ObservableObject {
    @Published var lastEvent: String = ""

    private var process: Process?
    private var stdin: FileHandle?
    private var readTask: Task<Void, Never>?

    func ensureStarted() throws {
        if process?.isRunning == true { return }

        let engineURL = Bundle.main.url(forAuxiliaryExecutable: "TransubPlayer.Engine")
            ?? Bundle.main.resourceURL?.appendingPathComponent("engine/TransubPlayer.Engine")
            ?? URL(fileURLWithPath: "./TransubPlayer.Engine")

        let proc = Process()
        proc.executableURL = engineURL
        let inPipe = Pipe()
        let outPipe = Pipe()
        proc.standardInput = inPipe
        proc.standardOutput = outPipe
        proc.standardError = Pipe()
        try proc.run()
        process = proc
        stdin = inPipe.fileHandleForWriting

        readTask = Task {
            let handle = outPipe.fileHandleForReading
            while !Task.isCancelled {
                guard let data = try? handle.read(upToCount: 4096), !data.isEmpty,
                      let text = String(data: data, encoding: .utf8) else {
                    try? await Task.sleep(nanoseconds: 50_000_000)
                    continue
                }
                for line in text.split(whereSeparator: \.isNewline) {
                    await MainActor.run { self.lastEvent = String(line) }
                }
            }
        }
    }

    func ping() async -> Bool {
        do {
            try ensureStarted()
            try send(["op": "ping"])
            try await Task.sleep(nanoseconds: 200_000_000)
            return lastEvent.contains("pong") || lastEvent.contains("ready")
        } catch {
            return false
        }
    }

    func shutdown() async {
        try? send(["op": "shutdown"])
        readTask?.cancel()
        process?.terminate()
        process = nil
        stdin = nil
    }

    private func send(_ obj: [String: Any]) throws {
        guard let stdin else { throw NSError(domain: "EngineClient", code: 1) }
        let data = try JSONSerialization.data(withJSONObject: obj)
        var line = data
        line.append(contentsOf: "\n".utf8)
        try stdin.write(contentsOf: line)
    }
}
