import Foundation

/// Keywords from a media filename (Win `MediaSearchQuery` parity).
struct MediaSearchQuery: Equatable {
    var primary: String
    var alternates: [String] = []
    var catalogCode: String?
    var isCatalogCode: Bool = false

    static func build(fromPath mediaPath: String) -> MediaSearchQuery {
        let stem = URL(fileURLWithPath: mediaPath).deletingPathExtension().lastPathComponent
        guard !stem.isEmpty else { return MediaSearchQuery(primary: "") }

        if let m = stem.range(of: #"\bfc2[-_ ]?ppv[-_ ]?(\d{6,7})\b"#, options: [.regularExpression, .caseInsensitive]) {
            let digits = String(stem[m]).replacingOccurrences(
                of: #"[^\d]"#,
                with: "",
                options: .regularExpression
            )
            if digits.count >= 6 {
                let code = "FC2-PPV-\(digits)"
                return MediaSearchQuery(primary: code, catalogCode: code, isCatalogCode: true)
            }
        }

        if let code = matchJavHyphen(stem) ?? matchJavCompact(stem) {
            return MediaSearchQuery(primary: code, catalogCode: code, isCatalogCode: true)
        }

        var alternates: [String] = []
        if let se = stem.range(of: #"\bS(\d{1,2})E(\d{1,2})\b"#, options: [.regularExpression, .caseInsensitive]) {
            alternates.append(String(stem[se]).uppercased())
        }
        return MediaSearchQuery(primary: cleanGeneralTitle(stem), alternates: alternates)
    }

    private static func matchJavHyphen(_ stem: String) -> String? {
        guard let regex = try? NSRegularExpression(
            pattern: #"\b([a-z]{2,5})[-_ ](\d{2,5}[a-z]?)\b"#,
            options: .caseInsensitive
        ) else { return nil }
        let ns = stem as NSString
        guard let m = regex.firstMatch(in: stem, range: NSRange(location: 0, length: ns.length)),
              m.numberOfRanges >= 3
        else { return nil }
        let a = ns.substring(with: m.range(at: 1)).uppercased()
        let b = ns.substring(with: m.range(at: 2)).uppercased()
        return "\(a)-\(b)"
    }

    private static func matchJavCompact(_ stem: String) -> String? {
        guard let regex = try? NSRegularExpression(
            pattern: #"\b([a-z]{2,5})(\d{3,5}[a-z]?)\b"#,
            options: .caseInsensitive
        ) else { return nil }
        let ns = stem as NSString
        guard let m = regex.firstMatch(in: stem, range: NSRange(location: 0, length: ns.length)),
              m.numberOfRanges >= 3
        else { return nil }
        let a = ns.substring(with: m.range(at: 1)).uppercased()
        let b = ns.substring(with: m.range(at: 2)).uppercased()
        return "\(a)-\(b)"
    }

    private static let noiseTokens: Set<String> = [
        "1080p", "720p", "2160p", "4k", "8k", "uhd", "fhd", "hd", "sd",
        "bluray", "blu-ray", "webrip", "web-dl", "webdl", "hdtv", "dvdrip",
        "x264", "x265", "h264", "h265", "hevc", "avc", "10bit", "aac", "dts",
        "remux", "repack", "proper", "extended", "uncut", "director",
        "yify", "yts", "rarbg", "hmax", "amzn", "nf", "web",
        "chinese", "chs", "cht", "eng", "japanese", "jp", "ja",
        "whisperjav", "mosaic", "uncensored", "censored",
    ]

    private static func cleanGeneralTitle(_ stem: String) -> String {
        var text = stem.replacingOccurrences(of: "_", with: " ")
            .replacingOccurrences(of: ".", with: " ")
        text = text.replacingOccurrences(of: #"\[[^\]]*\]"#, with: " ", options: .regularExpression)
        text = text.replacingOccurrences(of: #"\([^\)]*\)"#, with: " ", options: .regularExpression)
        text = text.replacingOccurrences(of: #"\{[^\}]*\}"#, with: " ", options: .regularExpression)
        let tokens = text.split { $0.isWhitespace }.map(String.init)
        var kept: [String] = []
        for raw in tokens {
            let t = raw.trimmingCharacters(in: CharacterSet(charactersIn: "-+"))
            guard !t.isEmpty else { continue }
            if noiseTokens.contains(t.lowercased()) { continue }
            if t.range(of: #"^\d{3,4}p$"#, options: [.regularExpression, .caseInsensitive]) != nil {
                continue
            }
            kept.append(t)
        }
        let joined = kept.joined(separator: " ").trimmingCharacters(in: .whitespacesAndNewlines)
        return joined.isEmpty ? stem.trimmingCharacters(in: .whitespacesAndNewlines) : joined
    }

    var keywords: [String] {
        var list: [String] = []
        let p = primary.trimmingCharacters(in: .whitespacesAndNewlines)
        if !p.isEmpty { list.append(p) }
        for alt in alternates {
            let t = alt.trimmingCharacters(in: .whitespacesAndNewlines)
            if !t.isEmpty, t.caseInsensitiveCompare(p) != .orderedSame {
                list.append(t)
            }
        }
        return list
    }
}
