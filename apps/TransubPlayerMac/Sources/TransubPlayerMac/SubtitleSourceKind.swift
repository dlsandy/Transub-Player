import Foundation

/// Control-bar subtitle source (not 译文/原文/双语 layout). Win `SubtitleSourceKind` parity.
enum SubtitleSourceKind: String, CaseIterable, Identifiable, Codable {
    case off
    case online
    case local
    case live

    var id: String { rawValue }

    var label: String {
        switch self {
        case .off: return "无字幕"
        case .online: return "联网字幕"
        case .local: return "本地字幕"
        case .live: return "实时字幕"
        }
    }

    var help: String {
        switch self {
        case .off: return "关闭字幕 · 不自动识别/翻译/在线查找"
        case .online: return "在线搜索字幕（SubtitleCat / 迅雷）"
        case .local: return "仅使用同目录外挂字幕，不启动识别"
        case .live: return "边看边识别；可优先同目录外挂"
        }
    }

    static func parse(_ raw: String?) -> SubtitleSourceKind {
        guard let raw, !raw.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return .live
        }
        switch raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "off", "none", "closed", "无", "关闭", "无字幕": return .off
        case "online", "net", "web", "subtitlecat", "联网", "在线", "联网字幕": return .online
        case "local", "file", "sidecar", "本地", "本地字幕": return .local
        default: return .live
        }
    }
}

enum ExternalSubOrigin: String, Equatable {
    case none
    case local
    case online
}
