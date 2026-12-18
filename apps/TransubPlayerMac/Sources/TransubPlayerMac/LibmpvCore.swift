import CMpv
import Darwin
import Foundation

/// In-process libmpv handle — commands + property observes (no window / no IPC).
///
/// Property writes use `mpv_set_property_async` so pause/volume never block the
/// command queue inside VO `flip_page` (that freeze looked like a full UI hang).
/// Commands still run on a background queue; a GL render pump on main keeps VO moving.
final class LibmpvCore: @unchecked Sendable {
    private var handle: OpaquePointer?
    private let lock = NSLock()
    private let commandQueue = DispatchQueue(label: "transub.libmpv.command")
    private var wakeupBox: Unmanaged<LibmpvCore>?
    private var lastForwardedTimePos: Double = -1
    private var asyncReplySerial: UInt64 = 1

    var onProperty: ((String, LibmpvValue) -> Void)?
    var onEof: (() -> Void)?

    enum LibmpvValue {
        case bool(Bool)
        case double(Double)
        case none
    }

    func create() throws {
        try commandQueue.sync {
            try createLocked()
        }
    }

    private func createLocked() throws {
        lock.lock()
        guard handle == nil else {
            lock.unlock()
            return
        }
        guard let h = mpv_create() else {
            lock.unlock()
            throw MpvError.startFailed("mpv_create failed")
        }
        handle = h
        lock.unlock()

        setOption("vo", "libmpv")
        setOption("hwdec", "auto")
        setOption("video-timing-offset", "0")
        setOption("keep-open", "yes")
        setOption("idle", "yes")
        setOption("input-default-bindings", "no")
        setOption("input-vo-keyboard", "no")
        setOption("osc", "no")
        setOption("ytdl", "no")
        setOption("volume-max", "130")
        setOption("sub-auto", "no")
        setOption("sub-codepage", "utf-8")
        setOption("sub-font", "PingFang SC")
        setOption("sub-font-size", "52")
        setOption("sub-color", "#FFFFFFFF")
        setOption("sub-border-color", "#E0000000")
        setOption("sub-border-size", "2.5")
        setOption("sub-scale", "1.0")
        setOption("blend-subtitles", "no")
        setOption("osd-level", "1")
        setOption("terminal", "no")
        setOption("msg-level", "all=warn")

        let box = Unmanaged.passRetained(self)
        wakeupBox = box
        mpv_set_wakeup_callback(h, { ctx in
            guard let ctx else { return }
            let core = Unmanaged<LibmpvCore>.fromOpaque(ctx).takeUnretainedValue()
            DispatchQueue.main.async { core.drainEvents() }
        }, box.toOpaque())

        let err = mpv_initialize(h)
        if err < 0 {
            mpv_set_wakeup_callback(h, nil, nil)
            if let box = wakeupBox {
                box.release()
                wakeupBox = nil
            }
            lock.lock()
            handle = nil
            lock.unlock()
            mpv_destroy(h)
            throw MpvError.startFailed(String(cString: mpv_error_string(err)))
        }

        _ = mpv_observe_property(h, 1, "time-pos", MPV_FORMAT_DOUBLE)
        _ = mpv_observe_property(h, 2, "duration", MPV_FORMAT_DOUBLE)
        _ = mpv_observe_property(h, 3, "pause", MPV_FORMAT_FLAG)
    }

    var rawHandle: OpaquePointer? {
        lock.lock(); defer { lock.unlock() }
        return handle
    }

    private func withHandle<T>(_ body: (OpaquePointer) -> T) -> T? {
        lock.lock()
        let h = handle
        lock.unlock()
        guard let h else { return nil }
        return body(h)
    }

    private func nextReplyId() -> UInt64 {
        lock.lock()
        asyncReplySerial &+= 1
        let id = asyncReplySerial
        lock.unlock()
        return id
    }

    func destroy() {
        let work = {
            self.lock.lock()
            let h = self.handle
            self.handle = nil
            self.lastForwardedTimePos = -1
            self.lock.unlock()
            if let h {
                mpv_set_wakeup_callback(h, nil, nil)
                mpv_terminate_destroy(h)
            }
            if let box = self.wakeupBox {
                box.release()
                self.wakeupBox = nil
            }
        }
        if DispatchQueue.getSpecific(key: Self.commandQueueKey) != nil {
            work()
        } else {
            commandQueue.async(execute: work)
        }
    }

    func getDouble(_ name: String) -> Double? {
        if Thread.isMainThread { return nil }
        return getDoubleUnlocked(name)
    }

    func getDoubleAsync(_ name: String) async -> Double? {
        await withCheckedContinuation { cont in
            commandQueue.async {
                cont.resume(returning: self.getDoubleUnlocked(name))
            }
        }
    }

    private func getDoubleUnlocked(_ name: String) -> Double? {
        withHandle { h in
            var v: Double = 0
            let err = mpv_get_property(h, name, MPV_FORMAT_DOUBLE, &v)
            guard err >= 0, v.isFinite else { return nil as Double? }
            return v
        } ?? nil
    }

    func getFlag(_ name: String) -> Bool? {
        if Thread.isMainThread { return nil }
        return getFlagUnlocked(name)
    }

    func getFlagAsync(_ name: String) async -> Bool? {
        await withCheckedContinuation { cont in
            commandQueue.async {
                cont.resume(returning: self.getFlagUnlocked(name))
            }
        }
    }

    private func getFlagUnlocked(_ name: String) -> Bool? {
        withHandle { h in
            var v: Int32 = 0
            let err = mpv_get_property(h, name, MPV_FORMAT_FLAG, &v)
            guard err >= 0 else { return nil as Bool? }
            return v != 0
        } ?? nil
    }

    func getInt(_ name: String) -> Int? {
        if Thread.isMainThread { return nil }
        return getIntUnlocked(name)
    }

    func getIntAsync(_ name: String) async -> Int? {
        await withCheckedContinuation { cont in
            commandQueue.async {
                cont.resume(returning: self.getIntUnlocked(name))
            }
        }
    }

    private func getIntUnlocked(_ name: String) -> Int? {
        withHandle { h in
            var v: Int64 = 0
            let err = mpv_get_property(h, name, MPV_FORMAT_INT64, &v)
            guard err >= 0 else { return nil as Int? }
            return Int(v)
        } ?? nil
    }

    func getString(_ name: String) -> String? {
        if Thread.isMainThread { return nil }
        return getStringUnlocked(name)
    }

    func getStringAsync(_ name: String) async -> String? {
        await withCheckedContinuation { cont in
            commandQueue.async {
                cont.resume(returning: self.getStringUnlocked(name))
            }
        }
    }

    private func getStringUnlocked(_ name: String) -> String? {
        withHandle { h in
            guard let cstr = mpv_get_property_string(h, name) else { return nil as String? }
            defer { mpv_free(cstr) }
            return String(cString: cstr)
        } ?? nil
    }

    @discardableResult
    func command(_ args: [String]) -> Int32 {
        if DispatchQueue.getSpecific(key: Self.commandQueueKey) != nil {
            return performCommand(args)
        }
        if Thread.isMainThread {
            assertionFailure("LibmpvCore.command from main — use commandAsync")
            commandQueue.async { _ = self.performCommand(args) }
            return 0
        }
        return commandQueue.sync { performCommand(args) }
    }

    /// Runs on the command queue. Relies on the GL render pump so VO flip can complete.
    func commandAsync(_ args: [String]) async -> Int32 {
        await withCheckedContinuation { cont in
            commandQueue.async {
                cont.resume(returning: self.performCommand(args))
            }
        }
    }

    private func performCommand(_ args: [String]) -> Int32 {
        guard let h = withHandle({ $0 }) else { return -1 }
        let owned = args.map { strdup($0) }
        defer { for p in owned where p != nil { free(p) } }
        var cArgs: [UnsafePointer<CChar>?] = owned.map { UnsafePointer($0) }
        cArgs.append(nil)
        return mpv_command(h, &cArgs)
    }

    /// Non-blocking — never waits on VO/render (fixes fullscreen-pause freeze).
    func setProperty(_ name: String, string value: String) {
        commandQueue.async {
            _ = self.withHandle { h in
                value.withCString { cstr in
                    var ptr: UnsafePointer<CChar>? = cstr
                    return mpv_set_property_async(
                        h, self.nextReplyId(), name, MPV_FORMAT_STRING, &ptr
                    )
                }
            }
        }
    }

    func setProperty(_ name: String, bool value: Bool) {
        commandQueue.async {
            _ = self.withHandle { h in
                var v: Int32 = value ? 1 : 0
                return mpv_set_property_async(
                    h, self.nextReplyId(), name, MPV_FORMAT_FLAG, &v
                )
            }
        }
    }

    func setProperty(_ name: String, double value: Double) {
        commandQueue.async {
            _ = self.withHandle { h in
                var v = value
                return mpv_set_property_async(
                    h, self.nextReplyId(), name, MPV_FORMAT_DOUBLE, &v
                )
            }
        }
    }

    private func setOption(_ name: String, _ value: String) {
        _ = withHandle { h in
            mpv_set_option_string(h, name, value)
        }
    }

    private func drainEvents() {
        while true {
            guard let h = withHandle({ $0 }) else { return }
            guard let ev = mpv_wait_event(h, 0) else { return }
            if ev.pointee.event_id == MPV_EVENT_NONE { return }

            let id = ev.pointee.event_id
            if id == MPV_EVENT_SET_PROPERTY_REPLY || id == MPV_EVENT_COMMAND_REPLY {
                continue
            }

            if id == MPV_EVENT_PROPERTY_CHANGE,
               let prop = ev.pointee.data?.assumingMemoryBound(to: mpv_event_property.self) {
                let name = prop.pointee.name.map { String(cString: $0) } ?? ""
                let format = prop.pointee.format
                let value: LibmpvValue
                if format == MPV_FORMAT_DOUBLE,
                   let ptr = prop.pointee.data?.assumingMemoryBound(to: Double.self) {
                    value = .double(ptr.pointee)
                } else if format == MPV_FORMAT_FLAG,
                          let ptr = prop.pointee.data?.assumingMemoryBound(to: Int32.self) {
                    value = .bool(ptr.pointee != 0)
                } else {
                    value = .none
                }
                if name == "time-pos", case .double(let seconds) = value {
                    lock.lock()
                    let skip = abs(seconds - lastForwardedTimePos) < 0.2
                    if !skip { lastForwardedTimePos = seconds }
                    lock.unlock()
                    if skip { continue }
                }
                onProperty?(name, value)
                continue
            }

            if id == MPV_EVENT_END_FILE {
                var reason = MPV_END_FILE_REASON_EOF
                if let data = ev.pointee.data {
                    reason = data.assumingMemoryBound(to: mpv_event_end_file.self).pointee.reason
                }
                if reason == MPV_END_FILE_REASON_EOF {
                    onEof?()
                }
                continue
            }
        }
    }

    private static let commandQueueKey = DispatchSpecificKey<UInt8>()

    init() {
        commandQueue.setSpecific(key: Self.commandQueueKey, value: 1)
    }
}
