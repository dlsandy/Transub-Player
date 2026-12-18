import Foundation

/// Parsed ASR / MT download state for Settings and the wait card.
struct ModelDownloadBoard: Equatable {
    var asr = ModelDownloadTrack(stage: .asr, label: "Whisper turbo")
    var mt = ModelDownloadTrack(stage: .mtModel, label: "翻译模型")
    /// Last apply() was an in-progress download event (not ready, not unrelated).
    var appliedProgress = false
    var progressStatusLine: String?

    var foreground: ModelDownloadTrack? {
        [asr, mt].filter(\.isActive).max { $0.touchedAt < $1.touchedAt }
    }

    mutating func beginAsr(now: Date = Date()) {
        asr.begin(stage: .asr, label: "Whisper turbo", now: now)
        appliedProgress = true
        progressStatusLine = asr.statusText
    }

    mutating func beginMt(label: String, now: Date = Date()) {
        mt.begin(stage: .mtModel, label: label, now: now)
        appliedProgress = true
        progressStatusLine = mt.statusText
    }

    mutating func failAsr(_ message: String, now: Date = Date()) {
        asr.fail(message, now: now)
        appliedProgress = true
        progressStatusLine = asr.statusText
    }

    mutating func failMt(_ message: String, now: Date = Date()) {
        mt.fail(message, now: now)
        appliedProgress = true
        progressStatusLine = mt.statusText
    }

    func track(for event: EngineEvent) -> ModelDownloadTrack {
        switch Self.target(for: event) {
        case .mt: return mt
        case .asr: return asr
        }
    }

    mutating func apply(_ event: EngineEvent, now: Date = Date()) {
        appliedProgress = false
        progressStatusLine = nil
        guard let update = Self.interpret(event) else { return }
        switch update.target {
        case .asr:
            asr.absorb(update, now: now)
            if asr.isActive || asr.isFailed {
                appliedProgress = true
                progressStatusLine = asr.statusText
            }
        case .mt:
            mt.absorb(update, now: now)
            if mt.isActive || mt.isFailed {
                appliedProgress = true
                progressStatusLine = mt.statusText
            }
        }
    }

    static func isProgressEvent(_ event: EngineEvent?) -> Bool {
        guard let event else { return false }
        if event.op == "error" {
            return (event.message ?? "").localizedCaseInsensitiveContains("download")
        }
        guard event.op == "status" else { return false }
        return interpret(event)?.keepsProgress == true
    }

    fileprivate enum Target { case asr, mt }

    fileprivate struct Update {
        var target: Target
        var kind: Kind
        var label: String?
        var stage: ModelDownloadTrack.Stage?
        var metrics: Metrics = Metrics()
        var keepsProgress: Bool = true
    }

    fileprivate enum Kind {
        case connecting
        case metrics
        case retry(String)
        case extracting
        case llamaReady
        case ggufReady
        case ready
        case failed(String)
        case probing(message: String, host: String?)
    }

    private static func target(for event: EngineEvent) -> Target {
        if event.op == "error" {
            let kind = (event.kind ?? "").lowercased()
            if kind == "mt" || kind == "llm" || kind == "gguf" || kind == "llama" { return .mt }
            if kind == "asr" || kind == "whisper" || kind == "turbo" { return .asr }
            let msg = (event.message ?? "").lowercased()
            if msg.contains("mt") || msg.contains("gguf") || msg.contains("llama") { return .mt }
            return .asr
        }
        return interpret(event)?.target ?? .asr
    }

    private static func interpret(_ event: EngineEvent) -> Update? {
        if event.op == "error" {
            let raw = event.message ?? ""
            guard raw.localizedCaseInsensitiveContains("download") else { return nil }
            return Update(target: target(for: event), kind: .failed(cleanError(raw)), keepsProgress: true)
        }
        guard event.op == "status", let text = event.text?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty else {
            return nil
        }
        let lower = text.lowercased()
        if lower == "download_started" {
            let kind = (event.kind ?? "asr").lowercased()
            if kind == "mt" || kind == "llm" || kind == "gguf" || kind == "llama" {
                let label = event.id.flatMap { $0.isEmpty ? nil : ManagedMtModels.spec(for: $0).label }
                return Update(target: .mt, kind: .connecting, label: label, stage: .mtModel)
            }
            return Update(target: .asr, kind: .connecting, label: "Whisper turbo", stage: .asr)
        }
        if lower == "asr_model_ready" || lower.hasPrefix("asr_model_ready:") {
            return Update(target: .asr, kind: .ready, keepsProgress: false)
        }
        if lower == "mt_runtime_ready" || lower.hasPrefix("mt_runtime_ready:") {
            return Update(target: .mt, kind: .ready, keepsProgress: false)
        }
        if lower == "extracting_mt_runtime" || lower.hasPrefix("extracting_mt_runtime:") {
            return Update(target: .mt, kind: .extracting)
        }
        if lower == "mt_llama_ready" {
            return Update(target: .mt, kind: .llamaReady)
        }
        if lower == "mt_gguf_ready" {
            return Update(target: .mt, kind: .ggufReady)
        }
        if lower.hasPrefix("download_retry:") {
            let host = String(text.dropFirst("download_retry:".count)).trimmingCharacters(in: .whitespaces)
            return Update(target: .asr, kind: .retry(host.isEmpty ? "镜像" : host))
        }
        if let parsed = parsePrefixed(text, prefix: "downloading_asr_model", target: .asr) { return parsed }
        if let parsed = parsePrefixed(text, prefix: "downloading_mt_runtime", target: .mt) { return parsed }
        if let parsed = parsePrefixed(text, prefix: "downloading_mt_gguf", target: .mt) { return parsed }
        return nil
    }

    private static func parsePrefixed(_ text: String, prefix: String, target: Target) -> Update? {
        let lower = text.lowercased()
        guard lower == prefix || lower.hasPrefix(prefix + ":") else { return nil }
        var payload = ""
        if lower.hasPrefix(prefix + ":") {
            payload = String(text.dropFirst(prefix.count + 1))
        }
        let (body, name) = splitName(payload)
        let stage: ModelDownloadTrack.Stage = target == .asr
            ? .asr
            : (prefix.contains("runtime") ? .mtRuntime : .mtModel)
        let resolvedName = name ?? (stage == .mtRuntime ? "llama-server" : nil)
        if body.lowercased().hasPrefix("retry:") {
            var host = String(body.dropFirst("retry:".count)).trimmingCharacters(in: .whitespaces)
            if host.hasSuffix("%") { host = String(host.dropLast()) }
            return Update(target: target, kind: .retry(host.isEmpty ? "镜像" : host), label: resolvedName, stage: stage)
        }
        if let probing = parseProbe(body) {
            return Update(target: target, kind: probing, label: resolvedName, stage: stage)
        }
        let metrics = parseMetrics(body)
        if body.isEmpty || body == "pending" || metrics.isEmpty {
            return Update(target: target, kind: .connecting, label: resolvedName, stage: stage)
        }
        return Update(target: target, kind: .metrics, label: resolvedName, stage: stage, metrics: metrics)
    }

    /// `probe:a,b` / `probe_pick:host:bytesPerSec:skipped` / `probe_none`.
    private static func parseProbe(_ body: String) -> Kind? {
        let trimmed = body.trimmingCharacters(in: .whitespaces)
        let lower = trimmed.lowercased()
        if lower == "probe_none" {
            return .probing(message: "测速都没有成功，改为逐个尝试…", host: nil)
        }
        if lower.hasPrefix("probe_pick:") {
            let rest = String(trimmed.dropFirst("probe_pick:".count))
            let parts = rest.split(separator: ":", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
            let host = parts.first?.trimmingCharacters(in: .whitespaces) ?? ""
            let bps = parts.count > 1 ? Int64(parts[1]) : nil
            let skipped = parts.count > 2
                ? parts[2].split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
                : []
            var message = host.isEmpty ? "已选定镜像" : "选用 \(host)"
            if let bps, bps > 0 {
                message += " · \(ByteFormat.string(bps))/s"
            }
            if !skipped.isEmpty {
                message += "，已跳过 " + skipped.joined(separator: "、")
            }
            return .probing(message: message, host: host.isEmpty ? nil : host)
        }
        if lower == "probe" || lower.hasPrefix("probe:") {
            let hosts = lower.hasPrefix("probe:")
                ? String(trimmed.dropFirst("probe:".count))
                    .split(separator: ",")
                    .map { $0.trimmingCharacters(in: .whitespaces) }
                    .filter { !$0.isEmpty }
                : []
            let message = hosts.isEmpty
                ? "正在测速…"
                : "正在测速 " + hosts.joined(separator: "、") + "…"
            return .probing(message: message, host: nil)
        }
        return nil
    }

    private static func splitName(_ payload: String) -> (body: String, name: String?) {
        guard let range = payload.range(of: " · ") else {
            return (payload.trimmingCharacters(in: .whitespaces), nil)
        }
        let body = String(payload[..<range.lowerBound]).trimmingCharacters(in: .whitespaces)
        let name = String(payload[range.upperBound...]).trimmingCharacters(in: .whitespaces)
        return (body, name.isEmpty ? nil : name)
    }

    fileprivate struct Metrics: Equatable {
        var received: Int64?
        var total: Int64?
        var fraction: Double?
        var isEmpty: Bool { received == nil && total == nil && fraction == nil }
    }

    private static func parseMetrics(_ body: String) -> Metrics {
        let trimmed = body.trimmingCharacters(in: .whitespaces)
        if trimmed.isEmpty || trimmed == "pending" { return Metrics() }
        if let bytes = parseByteTriple(trimmed) { return bytes }
        if let mb = parseMegabytes(trimmed) { return mb }
        if trimmed.hasSuffix("%"), let n = Int(trimmed.dropLast()), n >= 0 {
            return Metrics(fraction: min(1, Double(n) / 100))
        }
        if let n = Int(trimmed), (0...100).contains(n) {
            return Metrics(fraction: Double(n) / 100)
        }
        return Metrics()
    }

    /// `received/total/percent` with percent -1 when unknown.
    private static func parseByteTriple(_ body: String) -> Metrics? {
        let parts = body.split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard parts.count == 3,
              !parts[0].localizedCaseInsensitiveContains("mb"),
              let received = Int64(parts[0]),
              let total = Int64(parts[1]),
              let pct = Int(parts[2]) else { return nil }
        var metrics = Metrics(received: received)
        if total > 0 { metrics.total = total }
        if pct >= 0 { metrics.fraction = min(0.99, Double(pct) / 100) }
        return metrics
    }

    /// `100MB/1600MB:12%` from older Engine builds.
    private static func parseMegabytes(_ body: String) -> Metrics? {
        var core = body
        var pct: Int?
        if let colon = body.lastIndex(of: ":") {
            let tail = body[body.index(after: colon)...]
            if tail.hasSuffix("%"), let n = Int(tail.dropLast()) {
                pct = n
                core = String(body[..<colon])
            }
        }
        let segs = core.split(separator: "/").map(String.init)
        guard segs.count == 1 || segs.count == 2 else { return nil }
        func mb(_ token: String) -> Int64? {
            guard token.uppercased().hasSuffix("MB"), let n = Int64(token.dropLast(2)) else { return nil }
            return n * 1024 * 1024
        }
        guard let received = mb(segs[0]) else { return nil }
        var metrics = Metrics(received: received)
        if segs.count == 2, let total = mb(segs[1]), total > 0 { metrics.total = total }
        if let pct {
            metrics.fraction = min(0.99, Double(pct) / 100)
        } else if let total = metrics.total, total > 0 {
            metrics.fraction = min(0.99, Double(received) / Double(total))
        }
        return metrics
    }

    static func cleanError(_ raw: String) -> String {
        var text = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        let prefixes = ["error · ", "download_failed:"]
        var changed = true
        while changed {
            changed = false
            let lower = text.lowercased()
            for prefix in prefixes where lower.hasPrefix(prefix) {
                text = String(text.dropFirst(prefix.count)).trimmingCharacters(in: .whitespacesAndNewlines)
                changed = true
            }
        }
        switch text.lowercased() {
        case "all_mirrors_failed":
            return "所有镜像都失败了，请检查网络后重试"
        case "asr_model_incomplete", "mt_gguf_incomplete":
            return "文件不完整，请重试"
        case "managed_mt_disabled":
            return "本机翻译已关闭"
        default:
            break
        }
        if text.lowercased().hasPrefix("asr_model_too_small") || text.lowercased().hasPrefix("download_too_small") {
            return "文件不完整（\(text)），请重试"
        }
        return text.isEmpty ? "未知错误" : text
    }
}

struct ModelDownloadTrack: Equatable {
    enum Stage: Equatable {
        case asr
        case mtRuntime
        case mtModel
    }

    enum Phase: Equatable {
        case idle
        case connecting
        case downloading
        case retrying(host: String)
        case extracting
        case ready
        case failed(message: String)
    }

    var stage: Stage
    var label: String
    var phase: Phase = .idle
    var fraction: Double?
    var receivedBytes: Int64?
    var totalBytes: Int64?
    var speedBytesPerSec: Double?
    var mirrorHost: String?
    var note: String?
    var touchedAt: Date = .distantPast
    private var sampleBytes: Int64?
    private var sampleAt: Date?

    var isActive: Bool {
        switch phase {
        case .connecting, .downloading, .retrying, .extracting: return true
        case .idle, .ready, .failed: return false
        }
    }

    var isFailed: Bool {
        if case .failed = phase { return true }
        return false
    }

    var isReady: Bool {
        if case .ready = phase { return true }
        return false
    }

    var title: String {
        switch phase {
        case .extracting: return "正在解压翻译运行库"
        case .failed: return "下载失败"
        case .ready: return stage == .asr ? "识别模型已就绪" : "翻译模型已就绪"
        case .connecting, .downloading, .retrying, .idle:
            switch stage {
            case .asr: return "正在下载识别模型"
            case .mtRuntime: return "正在下载翻译运行库"
            case .mtModel: return "正在下载翻译模型"
            }
        }
    }

    var statusText: String {
        if let note, !note.isEmpty { return note }
        switch phase {
        case .idle:
            return ""
        case .connecting:
            switch stage {
            case .asr: return "正在连接识别模型镜像…"
            case .mtRuntime: return "正在连接翻译运行库下载…"
            case .mtModel: return "正在连接翻译模型下载…"
            }
        case .downloading:
            let via = mirrorHost.map { " · \($0)" } ?? ""
            if let fraction {
                return "正在下载 \(label)\(via) · \(percentText(fraction))"
            }
            if let receivedBytes, receivedBytes > 0 {
                return "正在下载 \(label)\(via) · 已下载 \(ByteFormat.string(receivedBytes))"
            }
            return "正在下载 \(label)\(via)…"
        case .retrying(let host):
            return "\(label) 这一路失败了，正在改用 \(host)…"
        case .extracting:
            return "正在解压 llama-server…"
        case .ready:
            return stage == .asr ? "识别模型已就绪" : "翻译模型已就绪"
        case .failed(let message):
            return "下载失败：\(message)"
        }
    }

    var failureDetail: String {
        if case .failed(let message) = phase { return message }
        return statusText
    }

    /// Sizes and speed. Percent stays in `statusText` so the settings caption is not repeated.
    var sizeSpeedLine: String? {
        var bits: [String] = []
        if let receivedBytes, let totalBytes, totalBytes > 0 {
            bits.append("\(ByteFormat.string(receivedBytes)) / \(ByteFormat.string(totalBytes))")
        } else if let receivedBytes, receivedBytes > 0 {
            bits.append("已下载 \(ByteFormat.string(receivedBytes))")
        }
        if let speedBytesPerSec, speedBytesPerSec >= 1 {
            bits.append("\(ByteFormat.string(Int64(speedBytesPerSec)))/s")
        }
        return bits.isEmpty ? nil : bits.joined(separator: " · ")
    }

    var overlayDetail: String {
        var bits: [String] = []
        if let receivedBytes, let totalBytes, totalBytes > 0 {
            bits.append("\(ByteFormat.string(receivedBytes)) / \(ByteFormat.string(totalBytes))")
        } else if let receivedBytes, receivedBytes > 0 {
            bits.append("已下载 \(ByteFormat.string(receivedBytes))")
        }
        if let fraction { bits.append(percentText(fraction)) }
        if let speedBytesPerSec, speedBytesPerSec >= 1 {
            bits.append("\(ByteFormat.string(Int64(speedBytesPerSec)))/s")
        }
        if !bits.isEmpty { return bits.joined(separator: " · ") }
        if let note, !note.isEmpty { return note }
        switch phase {
        case .connecting: return "正在连接镜像…"
        case .retrying(let host): return "正在改用 \(host)"
        case .extracting: return "请稍候…"
        default: return statusText
        }
    }

    var showsStallHint: Bool {
        if case .retrying = phase { return true }
        return false
    }

    mutating func begin(stage: Stage, label: String, now: Date) {
        self.stage = stage
        self.label = label
        phase = .connecting
        fraction = nil
        receivedBytes = nil
        totalBytes = nil
        speedBytesPerSec = nil
        mirrorHost = nil
        note = nil
        sampleBytes = nil
        sampleAt = nil
        touchedAt = now
    }

    mutating func fail(_ message: String, now: Date) {
        phase = .failed(message: ModelDownloadBoard.cleanError(message))
        note = nil
        speedBytesPerSec = nil
        touchedAt = now
    }

    fileprivate mutating func absorb(_ update: ModelDownloadBoard.Update, now: Date) {
        if let label = update.label, !label.isEmpty { self.label = label }
        if update.target == .mt, let stage = update.stage { self.stage = stage }
        if update.target == .asr { stage = .asr }
        note = nil
        touchedAt = now
        switch update.kind {
        case .connecting:
            phase = .connecting
            fraction = nil
            speedBytesPerSec = nil
        case .metrics:
            phase = .downloading
            noteBytes(update.metrics, now: now)
        case .retry(let host):
            phase = .retrying(host: host)
            fraction = nil
            receivedBytes = nil
            totalBytes = nil
            speedBytesPerSec = nil
            sampleBytes = nil
            sampleAt = nil
        case .extracting:
            stage = .mtRuntime
            label = "llama-server"
            phase = .extracting
            fraction = nil
            speedBytesPerSec = nil
        case .llamaReady:
            stage = .mtModel
            phase = .connecting
            fraction = nil
            speedBytesPerSec = nil
            note = "翻译运行库已就绪，正在准备模型…"
        case .ggufReady:
            stage = .mtModel
            phase = .connecting
            fraction = 1
            speedBytesPerSec = nil
            note = "翻译模型已下载，正在启动…"
        case .ready:
            phase = .ready
            fraction = 1
            speedBytesPerSec = nil
            note = nil
        case .failed(let message):
            phase = .failed(message: message)
            speedBytesPerSec = nil
            note = nil
        case .probing(let message, let host):
            phase = .connecting
            fraction = nil
            speedBytesPerSec = nil
            note = message
            if let host, !host.isEmpty { mirrorHost = host }
        }
    }

    private mutating func noteBytes(_ metrics: ModelDownloadBoard.Metrics, now: Date) {
        if let fraction = metrics.fraction { self.fraction = fraction }
        if let total = metrics.total { totalBytes = total }
        if let received = metrics.received {
            if let previous = sampleBytes, received > previous {
                let dt = now.timeIntervalSince(sampleAt ?? now)
                if dt >= 0.35 {
                    speedBytesPerSec = Double(received - previous) / dt
                    sampleBytes = received
                    sampleAt = now
                }
            } else {
                if received < (sampleBytes ?? 0) { speedBytesPerSec = nil }
                sampleBytes = received
                sampleAt = now
            }
            receivedBytes = received
            if self.fraction == nil, let total = totalBytes, total > 0, received > 0 {
                fraction = min(0.99, Double(received) / Double(total))
            }
        }
    }
}

private enum ByteFormat {
    static func string(_ bytes: Int64) -> String {
        let value = Double(bytes)
        let gib = 1024.0 * 1024.0 * 1024.0
        let mib = 1024.0 * 1024.0
        if value >= gib { return String(format: "%.2f GB", value / gib) }
        if value >= mib { return String(format: "%.1f MB", value / mib) }
        if value >= 1024 { return String(format: "%.0f KB", value / 1024) }
        return "\(bytes) B"
    }
}

private func percentText(_ fraction: Double) -> String {
    "\(Int((fraction * 100).rounded()))%"
}
