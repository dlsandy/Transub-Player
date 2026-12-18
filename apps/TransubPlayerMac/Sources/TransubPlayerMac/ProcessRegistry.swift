import Darwin
import Foundation

/// Tracks child PIDs so signal handlers can kill them without awaiting Swift concurrency.
enum ProcessRegistry {
    private static let queue = DispatchQueue(label: "transub.process-registry")
    /// Fixed slots for async-signal-safe teardown (mpv / engine / spare).
    // sig_atomic_t so the POSIX handler can read slots without taking a lock.
    private static var slot0: sig_atomic_t = 0
    private static var slot1: sig_atomic_t = 0
    private static var slot2: sig_atomic_t = 0
    private static var slot3: sig_atomic_t = 0

    static func register(_ pid: Int32) {
        guard pid > 1 else { return }
        queue.sync {
            if slot0 == 0 { slot0 = pid; return }
            if slot1 == 0 { slot1 = pid; return }
            if slot2 == 0 { slot2 = pid; return }
            if slot3 == 0 { slot3 = pid; return }
            slot0 = pid
        }
    }

    static func unregister(_ pid: Int32) {
        queue.sync {
            if slot0 == pid { slot0 = 0 }
            if slot1 == pid { slot1 = 0 }
            if slot2 == pid { slot2 = 0 }
            if slot3 == pid { slot3 = 0 }
        }
    }

    static func killAll() {
        let snapshot = queue.sync { [slot0, slot1, slot2, slot3].filter { $0 > 1 } }
        for pid in snapshot {
            ChildProcessJanitor.terminateGroup(pid: pid)
            ChildProcessJanitor.terminate(pid: pid, name: "child-\(pid)", waitSeconds: 0.4)
            unregister(pid)
        }
    }

    /// Async-signal-safe path used from POSIX signal handlers.
    static func killAllFromSignal() {
        let pids = [slot0, slot1, slot2, slot3]
        for pid in pids where pid > 1 {
            _ = kill(-pid, SIGKILL)
            _ = kill(pid, SIGKILL)
        }
    }
}
