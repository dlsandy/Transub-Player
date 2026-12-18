import Darwin
import Foundation
import Network

/// Minimal LAN HTTP file share for the current media.
final class LanShareServer: ObservableObject {
    @Published private(set) var isRunning = false
    @Published private(set) var urlText = ""
    @Published private(set) var errorText = ""

    private let lock = NSLock()
    private var listener: NWListener?
    private var mediaPath: String?
    private var listenGeneration = 0

    @MainActor
    func start(sharing path: String, preferredPort: UInt16 = 8765) {
        stop()
        lock.lock()
        mediaPath = path
        lock.unlock()
        listenGeneration += 1
        let startPort = preferredPort == 0 ? 8765 : preferredPort
        listen(on: startPort, generation: listenGeneration)
    }

    @MainActor
    func stop() {
        listenGeneration += 1
        listener?.cancel()
        listener = nil
        isRunning = false
        urlText = ""
    }

    @MainActor
    private func listen(on port: UInt16, generation: Int) {
        guard generation == listenGeneration else { return }
        do {
            let params = NWParameters.tcp
            guard let nwPort = NWEndpoint.Port(rawValue: port) else { return }
            let listener = try NWListener(using: params, on: nwPort)
            listener.newConnectionHandler = { [weak self] conn in
                self?.serve(conn)
            }
            listener.stateUpdateHandler = { [weak self] state in
                DispatchQueue.main.async {
                    guard let self, self.listenGeneration == generation else { return }
                    switch state {
                    case .ready:
                        self.isRunning = true
                        self.urlText = "http://\(Self.lanIP()):\(port)/"
                        self.errorText = ""
                    case .failed(let err):
                        listener.cancel()
                        if self.listener === listener {
                            self.listener = nil
                        }
                        if port < 8774 {
                            self.listen(on: port + 1, generation: generation)
                        } else {
                            self.errorText = err.localizedDescription
                            self.isRunning = false
                        }
                    default:
                        break
                    }
                }
            }
            listener.start(queue: .global(qos: .utility))
            self.listener = listener
        } catch {
            if port < 8774 {
                listen(on: port + 1, generation: generation)
            } else {
                errorText = error.localizedDescription
            }
        }
    }

    private func serve(_ conn: NWConnection) {
        lock.lock()
        let path = mediaPath
        lock.unlock()
        conn.start(queue: .global(qos: .utility))
        conn.receive(minimumIncompleteLength: 1, maximumLength: 8192) { data, _, _, _ in
            self.respond(conn, request: data, path: path)
        }
    }

    /// Stream the file. Loading a whole movie with `Data(contentsOf:)` would pin it in RAM.
    private func respond(_ conn: NWConnection, request _: Data?, path: String?) {
        guard let path, FileManager.default.fileExists(atPath: path) else {
            sendBytes(conn, Data("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".utf8)) {
                conn.cancel()
            }
            return
        }
        let size = (try? FileManager.default.attributesOfItem(atPath: path)[.size] as? NSNumber)?.int64Value ?? 0
        guard let handle = FileHandle(forReadingAtPath: path) else {
            conn.cancel()
            return
        }
        let name = sanitizedFileName(URL(fileURLWithPath: path).lastPathComponent)
        let header = """
        HTTP/1.1 200 OK\r
        Content-Type: application/octet-stream\r
        Content-Length: \(size)\r
        Content-Disposition: attachment; filename="\(name)"\r
        Connection: close\r
        \r

        """
        sendBytes(conn, Data(header.utf8)) {
            self.stream(conn, handle: handle)
        }
    }

    private func stream(_ conn: NWConnection, handle: FileHandle) {
        let chunk: Data
        do {
            chunk = try handle.read(upToCount: 256 * 1024) ?? Data()
        } catch {
            try? handle.close()
            conn.cancel()
            return
        }
        if chunk.isEmpty {
            try? handle.close()
            conn.cancel()
            return
        }
        conn.send(content: chunk, completion: .contentProcessed { [weak self] error in
            if error != nil {
                try? handle.close()
                conn.cancel()
                return
            }
            // Hop off the completion stack so a long file cannot overflow it.
            DispatchQueue.global(qos: .utility).async {
                self?.stream(conn, handle: handle)
            }
        })
    }

    private func sendBytes(_ conn: NWConnection, _ data: Data, done: @escaping () -> Void) {
        conn.send(content: data, completion: .contentProcessed { error in
            if error != nil {
                conn.cancel()
                return
            }
            done()
        })
    }

    private func sanitizedFileName(_ name: String) -> String {
        name.replacingOccurrences(of: "\"", with: "'")
            .replacingOccurrences(of: "\r", with: "")
            .replacingOccurrences(of: "\n", with: "")
    }

    private static func lanIP() -> String {
        var address = "127.0.0.1"
        var ifaddr: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&ifaddr) == 0, let first = ifaddr else { return address }
        defer { freeifaddrs(ifaddr) }
        for ptr in sequence(first: first, next: { $0.pointee.ifa_next }) {
            let iface = ptr.pointee
            guard let addr = iface.ifa_addr else { continue }
            guard addr.pointee.sa_family == UInt8(AF_INET) else { continue }
            let name = String(cString: iface.ifa_name)
            guard name.hasPrefix("en") || name.hasPrefix("bridge") else { continue }
            var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            getnameinfo(
                addr,
                socklen_t(addr.pointee.sa_len),
                &hostname,
                socklen_t(hostname.count),
                nil,
                0,
                NI_NUMERICHOST
            )
            let ip = String(cString: hostname)
            if ip.hasPrefix("127.") { continue }
            address = ip
            break
        }
        return address
    }
}
