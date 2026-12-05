import Darwin
import Foundation

/// Best-effort cleanup for sidecar processes (mpv / Engine) we spawned.
enum ChildProcessJanitor {
    static func terminate(pid: Int32, name: String, waitSeconds: Double = 1.5) {
        guard pid > 1 else { return }
        if kill(pid, 0) != 0 { return }
        _ = kill(pid, SIGTERM)
        let deadline = Date().addingTimeInterval(waitSeconds)
        while Date() < deadline {
            if kill(pid, 0) != 0 { return }
            usleep(50_000)
        }
        if kill(pid, 0) == 0 {
            _ = kill(pid, SIGKILL)
        }
    }

    static func terminateGroup(pid: Int32) {
        guard pid > 1 else { return }
        // Negative pid: signal the process group (mpv may ignore SIGHUP from shell).
        _ = kill(-pid, SIGTERM)
        usleep(200_000)
        if kill(pid, 0) == 0 {
            _ = kill(-pid, SIGKILL)
            _ = kill(pid, SIGKILL)
        }
    }
}
