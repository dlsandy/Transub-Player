import Foundation

/// User taste for one-shot scene tone grading (Win `SceneTonePreference`).
enum SceneTonePreference: String, CaseIterable, Identifiable, Codable {
    case natural
    case bright
    case vivid
    case anime
    case warm
    case cool
    case cinematic
    case film
    case atmosphere
    case eraRefresh = "era_refresh"

    var id: String { rawValue }

    var label: String {
        switch self {
        case .natural: return "自然"
        case .bright: return "提亮"
        case .vivid: return "鲜艳"
        case .anime: return "番剧"
        case .warm: return "暖调"
        case .cool: return "冷调"
        case .cinematic: return "电影"
        case .film: return "胶片"
        case .atmosphere: return "氛围"
        case .eraRefresh: return "旧作焕新"
        }
    }

    static func parse(_ raw: String?) -> SceneTonePreference {
        guard let raw, !raw.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return .natural
        }
        switch raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "vivid", "vibrant": return .vivid
        case "cinematic", "cinema", "movie": return .cinematic
        case "film", "vintage": return .film
        case "atmosphere", "mood", "fog", "aesthetic": return .atmosphere
        case "era_refresh", "era-refresh", "restore", "retro_clear", "旧作焕新": return .eraRefresh
        case "bright", "lift", "brighten", "提亮": return .bright
        case "warm", "warmth", "暖调": return .warm
        case "cool", "cold", "teal", "冷调": return .cool
        case "anime", "cartoon", "番剧", "动画": return .anime
        default: return .natural
        }
    }
}

enum SceneToneIntensity: String, CaseIterable, Identifiable, Codable {
    case weak
    case medium
    case strong

    var id: String { rawValue }

    var label: String {
        switch self {
        case .weak: return "弱"
        case .medium: return "中"
        case .strong: return "强"
        }
    }

    var factor: Double {
        switch self {
        case .weak: return 0.62
        case .strong: return 1.28
        case .medium: return 1.0
        }
    }

    static func parse(_ raw: String?) -> SceneToneIntensity {
        guard let raw, !raw.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return .medium
        }
        switch raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "weak", "low", "mild", "light": return .weak
        case "strong", "high": return .strong
        default: return .medium
        }
    }
}

enum SceneToneUiPhase: String, Equatable {
    case off
    case analyzing
    case active
    case following
    case paused
    case baselineOnly
}

struct SceneToneUiState: Equatable {
    var phase: SceneToneUiPhase
    var sceneTag: String?
    var preference: SceneTonePreference
    var intensity: SceneToneIntensity
    var followEnabled: Bool
    var followPaused: Bool
}

/// Perceptual frame stats (0–100 luminance scale).
struct SceneToneMetrics: Equatable {
    var meanL: Double = 50
    var medianL: Double = 50
    var stdL: Double = 25
    var p5L: Double = 10
    var p95L: Double = 90
    var shadowClip: Double = 0
    var highlightClip: Double = 0
    var meanChroma: Double = 20
    var warmthCast: Double = 0
    var sharpnessVar: Double = 300
}
