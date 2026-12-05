import Darwin
import Foundation

/// mpv JSON IPC over a Unix domain socket (`--input-ipc-server=`).
final class MpvIpcClient: @unchecked Sendable {
    private let socketPath: String
    private var handle: FileHandle?
    private var buffer = Data()
    private var nextId = 1
    private var pending: [Int: CheckedContinuation<[String: Any]?, Never>] = [:]
    private let queue = DispatchQueue(label: "transub.mpv.ipc")
    var onEvent: (@Sendable ([String: Any]) -> Void)?

    init(socketPath: String) {
        self.socketPath = socketPath
    }

    func connect(timeoutSeconds: TimeInterval = 5) async throws {
        let deadline = Date().addingTimeInterval(timeoutSeconds)
        var lastError: Error?
        while Date() < deadline {
            do {
                try connectOnce()
                startReader()
                return
            } catch {
                lastError = error
                try await Task.sleep(nanoseconds: 50_000_000)
            }
        }
        throw lastError ?? MpvError.ipcConnectFailed(socketPath)
    }

    func close() {
        handle?.readabilityHandler = nil
        try? handle?.close()
        handle = nil
        let waiters: [CheckedContinuation<[String: Any]?, Never>] = queue.sync {
            let values = Array(pending.values)
            pending.removeAll()
            return values
        }
        for cont in waiters {
            cont.resume(returning: nil)
        }
        try? FileManager.default.removeItem(atPath: socketPath)
    }

    @discardableResult
    func command(_ args: [Any], wait: Bool = false) async -> [String: Any]? {
        let id: Int = queue.sync {
            let current = nextId
            nextId += 1
            return current
        }

        var payload: [String: Any] = ["command": args]
        if wait { payload["request_id"] = id }

        guard let data = try? JSONSerialization.data(withJSONObject: payload) else { return nil }
        var line = data
        line.append(contentsOf: "\n".utf8)

        do {
            try handle?.write(contentsOf: line)
        } catch {
            return nil
        }

        guard wait else { return nil }
        return await withCheckedContinuation { cont in
            queue.sync { pending[id] = cont }
        }
    }

    func observeProperty(_ name: String, id: Int) async {
        _ = await command(["observe_property", id, name], wait: false)
    }

    private func connectOnce() throws {
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { throw MpvError.ipcConnectFailed(socketPath) }

        var addr = sockaddr_un()
        addr.sun_family = sa_family_t(AF_UNIX)
        let path = socketPath
        let maxLen = MemoryLayout.size(ofValue: addr.sun_path) - 1
        guard path.utf8.count < maxLen else {
            Darwin.close(fd)
            throw MpvError.ipcConnectFailed(socketPath)
        }
        path.withCString { src in
            withUnsafeMutablePointer(to: &addr.sun_path.0) { dst in
                _ = strcpy(dst, src)
            }
        }

        let len = socklen_t(MemoryLayout<sockaddr_un>.stride)
        let ok = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                Darwin.connect(fd, $0, len)
            }
        }
        if ok != 0 {
            Darwin.close(fd)
            throw MpvError.ipcConnectFailed(socketPath)
        }
        // Non-blocking so a stuck peer cannot freeze callers.
        let flags = fcntl(fd, F_GETFL)
        if flags >= 0 {
            _ = fcntl(fd, F_SETFL, flags | O_NONBLOCK)
        }
        handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
    }

    private func startReader() {
        guard let handle else { return }
        handle.readabilityHandler = { [weak self] h in
            let chunk = h.availableData
            if chunk.isEmpty {
                h.readabilityHandler = nil
                return
            }
            self?.ingest(chunk)
        }
    }

    private func ingest(_ chunk: Data) {
        queue.async {
            self.buffer.append(chunk)
            while let range = self.buffer.range(of: Data([0x0A])) {
                let lineData = self.buffer.subdata(in: self.buffer.startIndex..<range.lowerBound)
                self.buffer.removeSubrange(self.buffer.startIndex..<range.upperBound)
                guard let line = String(data: lineData, encoding: .utf8),
                      let obj = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any]
                else { continue }

                if let req = obj["request_id"] as? Int {
                    let cont = self.pending.removeValue(forKey: req)
                    cont?.resume(returning: obj)
                } else {
                    self.onEvent?(obj)
                }
            }
        }
    }
}

enum MpvError: LocalizedError {
    case binaryMissing
    case viewNotReady
    case ipcConnectFailed(String)
    case startFailed(String)
    case libMissing

    var errorDescription: String? {
        switch self {
        case .binaryMissing:
            return "mpv not found — run bash tools/fetch-mpv-mac.sh"
        case .libMissing:
            return "libmpv not found — brew install mpv"
        case .viewNotReady:
            return "Video surface not ready"
        case .ipcConnectFailed(let path):
            return "mpv IPC connect failed: \(path)"
        case .startFailed(let msg):
            return "mpv start failed: \(msg)"
        }
    }
}
