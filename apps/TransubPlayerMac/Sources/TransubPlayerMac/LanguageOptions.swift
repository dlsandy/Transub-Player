import Foundation

/// ASR source + MT target catalogs for Settings and the transport bar (Win SourceLanguages / TranslateTargets).
enum LanguageOptions {
    struct Option: Identifiable, Equatable {
        var id: String { code }
        var code: String
        /// Compact bar label (≈ Windows 68px combo).
        var shortLabel: String
        var fullLabel: String
    }

    static let sources: [Option] = [
        Option(code: "auto", shortLabel: "自动", fullLabel: "自动检测"),
        Option(code: "ja", shortLabel: "日语", fullLabel: "日本語"),
        Option(code: "ko", shortLabel: "韩语", fullLabel: "한국어"),
        Option(code: "en", shortLabel: "英语", fullLabel: "English"),
        Option(code: "es", shortLabel: "西语", fullLabel: "Español"),
        Option(code: "zh", shortLabel: "中文", fullLabel: "中文"),
    ]

    static let targets: [Option] = [
        Option(code: "zh", shortLabel: "简中", fullLabel: "简体中文"),
        Option(code: "zh-Hant", shortLabel: "繁中", fullLabel: "繁體中文"),
        Option(code: "en", shortLabel: "英语", fullLabel: "English"),
        Option(code: "es", shortLabel: "西语", fullLabel: "Español"),
        Option(code: "pt-BR", shortLabel: "葡语", fullLabel: "Português (Brasil)"),
        Option(code: "ja", shortLabel: "日语", fullLabel: "日本語"),
        Option(code: "ko", shortLabel: "韩语", fullLabel: "한국어"),
        Option(code: "ru", shortLabel: "俄语", fullLabel: "Русский"),
    ]

    static func normalizeSource(_ raw: String?) -> String {
        let t = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch t {
        case "ja", "jp", "jpn", "japanese": return "ja"
        case "ko", "kr", "kor", "korean": return "ko"
        case "en", "eng", "english": return "en"
        case "es", "spa", "esp", "spanish", "español", "espanol": return "es"
        case "zh", "cn", "cmn", "yue", "zh-cn", "zh-tw", "zh-hk", "zh-hans", "zh-hant",
             "chinese", "cantonese", "mandarin":
            return "zh"
        default: return "auto"
        }
    }

    static func normalizeTarget(_ raw: String?) -> String {
        let t = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased()
            .replacingOccurrences(of: "_", with: "-")
        switch t {
        case "en", "eng", "english": return "en"
        case "es", "spa", "esp", "spanish", "español", "espanol": return "es"
        case "pt-br", "pt", "pt-pt", "portuguese", "português", "portugues", "brazilian", "brazil":
            return "pt-BR"
        case "ja", "jp", "japanese": return "ja"
        case "ko", "kr", "korean": return "ko"
        case "ru", "rus", "russian": return "ru"
        case "zh-hant", "zh-tw", "zh-hk", "zh-mo", "zht", "hant", "traditional", "traditional-chinese":
            return "zh-Hant"
        default: return "zh"
        }
    }

    static func sourceOption(for raw: String?) -> Option {
        let code = normalizeSource(raw)
        return sources.first { $0.code == code } ?? sources[0]
    }

    static func targetOption(for raw: String?) -> Option {
        let code = normalizeTarget(raw)
        return targets.first { $0.code == code } ?? targets[0]
    }
}
