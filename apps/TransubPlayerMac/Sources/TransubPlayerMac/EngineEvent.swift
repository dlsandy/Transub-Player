import Foundation

/// One NDJSON event from TransubPlayer.Engine (docs/player-engine-protocol.md).
struct EngineEvent: Equatable, Sendable {
    var op: String
    var media: String?
    var text: String?
    var message: String?
    var reason: String?
    var kind: String?
    var id: String?
    var path: String?
    var llmBaseUrl: String?
    var seconds: Double?
    var version: String?
    var protocolVersion: Int?
    var rawJSON: String

    static func parse(line: String) -> EngineEvent? {
        let trimmed = line.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty,
              let data = trimmed.data(using: .utf8),
              let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let op = obj["op"] as? String
        else { return nil }

        return EngineEvent(
            op: op,
            media: obj["media"] as? String,
            text: obj["text"] as? String,
            message: obj["message"] as? String,
            reason: obj["reason"] as? String,
            kind: obj["kind"] as? String,
            id: obj["id"] as? String,
            path: obj["path"] as? String,
            llmBaseUrl: obj["llm_base_url"] as? String,
            seconds: Self.double(obj["seconds"]),
            version: obj["version"] as? String,
            protocolVersion: obj["protocol_version"] as? Int,
            rawJSON: trimmed
        )
    }

    private static func double(_ value: Any?) -> Double? {
        switch value {
        case let d as Double: return d
        case let i as Int: return Double(i)
        case let n as NSNumber: return n.doubleValue
        default: return nil
        }
    }
}
