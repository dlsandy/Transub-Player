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

    @MainActor
    func start(sharing path: String) {
        stop()
        lock.lock()
        mediaPath = path
        lock.unlock()
        do {
            let params = NWParameters.tcp
            let listener = try NWListener(using: params, on: 8765)
            listener.newConnectionHandler = { [weak self] conn in
                self?.serve(conn)
            }
            listener.stateUpdateHandler = { [weak self] state in
                DispatchQueue.main.async {
                    switch state {
                    case .ready:
                        self?.isRunning = true
                        self?.urlText = "http://\(Self.lanIP()):8765/"
                        self?.errorText = ""
                    case .failed(let err):
                        self?.errorText = err.localizedDescription
                        self?.isRunning = false
                    default:
                        break
                    }
                }
            }
            listener.start(queue: .global(qos: .utility))
            self.listener = listener
        } catch {
            errorText = error.localizedDescription
        }
    }

    @MainActor
    func stop() {
        listener?.cancel()
        listener = nil
        isRunning = false
        urlText = ""
    }

    private func serve(_ conn: NWConnection) {
        lock.lock()
        let path = mediaPath
        lock.unlock()
        conn.start(queue: .global(qos: .utility))
        conn.receive(minimumIncompleteLength: 1, maximumLength: 4096) { _, _, _, _ in
            guard let path else {
                conn.cancel()
                return
            }
            let name = URL(fileURLWithPath: path).lastPathComponent
            let body = (try? Data(contentsOf: URL(fileURLWithPath: path))) ?? Data("file missing".utf8)
            let contentType = body.count > 20 ? "application/octet-stream" : "text/plain"
            let header = """
            HTTP/1.1 200 OK\r
            Content-Type: \(contentType)\r
            Content-Length: \(body.count)\r
            Content-Disposition: attachment; filename="\(name)"\r
            Connection: close\r
            \r

            """
            var payload = Data(header.utf8)
            payload.append(body)
            conn.send(content: payload, completion: .contentProcessed { _ in
                conn.cancel()
            })
        }
    }

    private static func lanIP() -> String {
        var address = "127.0.0.1"
        var ifaddr: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&ifaddr) == 0, let first = ifaddr else { return address }
        defer { freeifaddrs(ifaddr) }
        for ptr in sequence(first: first, next: { $0.pointee.ifa_next }) {
            let iface = ptr.pointee
            guard iface.ifa_addr.pointee.sa_family == UInt8(AF_INET) else { continue }
            let name = String(cString: iface.ifa_name)
            guard name.hasPrefix("en") || name.hasPrefix("bridge") else { continue }
            var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            getnameinfo(
                iface.ifa_addr,
                socklen_t(iface.ifa_addr.pointee.sa_len),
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
