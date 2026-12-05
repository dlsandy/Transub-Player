import CMpv
import Darwin
import Foundation

/// In-process libmpv handle — commands + property observes (no window / no IPC).
final class LibmpvCore: @unchecked Sendable {
    private var handle: OpaquePointer?
    private let lock = NSLock()
    private var wakeupBox: Unmanaged<LibmpvCore>?

    /// Fired on main queue with decoded property updates / eof.
    var onProperty: ((String, LibmpvValue) -> Void)?
    var onEof: (() -> Void)?

    enum LibmpvValue {
        case bool(Bool)
        case double(Double)
        case none
    }

    func create() throws {
        lock.lock()
        defer { lock.unlock() }
        guard handle == nil else { return }
        guard let h = mpv_create() else {
            throw MpvError.startFailed("mpv_create failed")
        }
        handle = h
        setOptionLocked("vo", "libmpv")
        setOptionLocked("hwdec", "auto")
        setOptionLocked("keep-open", "yes")
        setOptionLocked("idle", "yes")
        setOptionLocked("input-default-bindings", "no")
        setOptionLocked("input-vo-keyboard", "no")
        setOptionLocked("osc", "no")
        setOptionLocked("ytdl", "no")
        setOptionLocked("volume-max", "130")
        setOptionLocked("sub-auto", "fuzzy")
        setOptionLocked("sub-codepage", "utf-8")
        setOptionLocked("sub-font", "PingFang SC")
        setOptionLocked("osd-level", "1")
        setOptionLocked("terminal", "no")
        setOptionLocked("msg-level", "all=warn")

        let box = Unmanaged.passRetained(self)
        wakeupBox = box
        mpv_set_wakeup_callback(h, { ctx in
            guard let ctx else { return }
            let core = Unmanaged<LibmpvCore>.fromOpaque(ctx).takeUnretainedValue()
            DispatchQueue.main.async { core.drainEvents() }
        }, box.toOpaque())

        let err = mpv_initialize(h)
        if err < 0 {
            mpv_destroy(h)
            handle = nil
            throw MpvError.startFailed(String(cString: mpv_error_string(err)))
        }

        _ = mpv_observe_property(h, 1, "time-pos", MPV_FORMAT_DOUBLE)
        _ = mpv_observe_property(h, 2, "duration", MPV_FORMAT_DOUBLE)
        _ = mpv_observe_property(h, 3, "pause", MPV_FORMAT_FLAG)
        _ = mpv_observe_property(h, 4, "eof-reached", MPV_FORMAT_FLAG)
    }

    var rawHandle: OpaquePointer? {
        lock.lock(); defer { lock.unlock() }
        return handle
    }

    func destroy() {
        lock.lock()
        let h = handle
        handle = nil
        lock.unlock()
        if let h {
            mpv_set_wakeup_callback(h, nil, nil)
            mpv_terminate_destroy(h)
        }
        if let box = wakeupBox {
            box.release()
            wakeupBox = nil
        }
        // Keep onProperty / onEof — MpvPlayer owns those closures for the process lifetime.
        // Clearing them here made every start()→stop()→create() drop time-pos/duration updates.
    }

    /// Synchronous property read (fallback when observe events are missed).
    func getDouble(_ name: String) -> Double? {
        lock.lock(); defer { lock.unlock() }
        guard let h = handle else { return nil }
        var v: Double = 0
        let err = mpv_get_property(h, name, MPV_FORMAT_DOUBLE, &v)
        guard err >= 0, v.isFinite else { return nil }
        return v
    }

    func getFlag(_ name: String) -> Bool? {
        lock.lock(); defer { lock.unlock() }
        guard let h = handle else { return nil }
        var v: Int32 = 0
        let err = mpv_get_property(h, name, MPV_FORMAT_FLAG, &v)
        guard err >= 0 else { return nil }
        return v != 0
    }

    @discardableResult
    func command(_ args: [String]) -> Int32 {
        lock.lock()
        guard let h = handle else { lock.unlock(); return -1 }
        var owned = args.map { strdup($0) }
        defer { for p in owned where p != nil { free(p) } }
        var cArgs: [UnsafePointer<CChar>?] = owned.map { UnsafePointer($0) }
        cArgs.append(nil)
        let err = mpv_command(h, &cArgs)
        lock.unlock()
        return err
    }

    func setProperty(_ name: String, string value: String) {
        lock.lock(); defer { lock.unlock() }
        guard let h = handle else { return }
        _ = mpv_set_property_string(h, name, value)
    }

    func setProperty(_ name: String, bool value: Bool) {
        lock.lock(); defer { lock.unlock() }
        guard let h = handle else { return }
        var v: Int32 = value ? 1 : 0
        _ = mpv_set_property(h, name, MPV_FORMAT_FLAG, &v)
    }

    func setProperty(_ name: String, double value: Double) {
        lock.lock(); defer { lock.unlock() }
        guard let h = handle else { return }
        var v = value
        _ = mpv_set_property(h, name, MPV_FORMAT_DOUBLE, &v)
    }

    private func setOptionLocked(_ name: String, _ value: String) {
        guard let h = handle else { return }
        _ = mpv_set_option_string(h, name, value)
    }

    private func drainEvents() {
        while true {
            lock.lock()
            guard let h = handle else { lock.unlock(); return }
            guard let ev = mpv_wait_event(h, 0) else { lock.unlock(); return }
            if ev.pointee.event_id == MPV_EVENT_NONE { lock.unlock(); return }

            let id = ev.pointee.event_id
            if id == MPV_EVENT_PROPERTY_CHANGE, let prop = ev.pointee.data?.assumingMemoryBound(to: mpv_event_property.self) {
                let name = prop.pointee.name.map { String(cString: $0) } ?? ""
                let format = prop.pointee.format
                let value: LibmpvValue
                if format == MPV_FORMAT_DOUBLE, let ptr = prop.pointee.data?.assumingMemoryBound(to: Double.self) {
                    value = .double(ptr.pointee)
                } else if format == MPV_FORMAT_FLAG, let ptr = prop.pointee.data?.assumingMemoryBound(to: Int32.self) {
                    value = .bool(ptr.pointee != 0)
                } else {
                    value = .none
                }
                lock.unlock()
                onProperty?(name, value)
                continue
            }

            if id == MPV_EVENT_END_FILE {
                lock.unlock()
                onEof?()
                continue
            }

            lock.unlock()
        }
    }
}
