import Darwin
import Foundation

/// Ensures mpv / Engine are killed on SIGTERM/SIGINT (external kill / Ctrl+C).
enum SignalTrap {
    private static var installed = false

    static func install() {
        guard !installed else { return }
        installed = true
        signal(SIGPIPE, SIG_IGN)
        signal(SIGTERM, transubPosixSignalHandler)
        signal(SIGINT, transubPosixSignalHandler)
    }
}

private func transubPosixSignalHandler(_ sig: Int32) {
    ProcessRegistry.killAllFromSignal()
    _exit(sig)
}
