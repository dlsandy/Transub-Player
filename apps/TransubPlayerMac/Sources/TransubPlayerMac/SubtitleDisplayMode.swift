import Foundation

/// Matches Windows `SubtitleDisplayMode` / keys 1·2·3.
enum SubtitleDisplayMode: String, CaseIterable, Identifiable {
    case zh
    case source
    case dual
    case off

    var id: String { rawValue }

    var label: String {
        switch self {
        case .zh: return "译文"
        case .source: return "原文"
        case .dual: return "双语"
        case .off: return "关闭"
        }
    }

    /// Keyboard digit → mode (1 译文 / 2 原文 / 3 双语).
    static func fromDigitKey(_ key: String) -> SubtitleDisplayMode? {
        switch key {
        case "1": return .zh
        case "2": return .source
        case "3": return .dual
        default: return nil
        }
    }
}
