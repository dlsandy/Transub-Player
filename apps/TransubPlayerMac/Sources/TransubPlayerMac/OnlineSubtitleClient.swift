import Foundation

enum OnlineSubtitleProvider: String, CaseIterable, Identifiable {
    case subtitleCat
    case xunlei

    var id: String { rawValue }
    var label: String {
        switch self {
        case .subtitleCat: return "SubtitleCat"
        case .xunlei: return "迅雷"
        }
    }
}

struct OnlineSubtitleResult: Identifiable, Equatable {
    var id: String { "\(source)|\(directUrl ?? detailPath)|\(title)" }
    var title: String
    var detailPath: String
    var size: String
    var downloads: Int
    var score: Int = 0
    var source: String
    var directUrl: String?
}

/// Online subtitle search: SubtitleCat first, Xunlei fallback (Win `SubtitleCatClient` lean port).
enum OnlineSubtitleClient {
    private static let xunleiAPI = "https://api-shoulei-ssl.xunlei.com/oracle/subtitle"
    private static let catHosts = ["subtitlecat.com", "www.subtitlecat.com"]
    private static let ua =
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Safari/605.1.15"

    private static let session: URLSession = {
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 18
        cfg.timeoutIntervalForResource = 45
        cfg.httpAdditionalHeaders = [
            "User-Agent": ua,
            "Accept-Language": "zh-CN,zh;q=0.9,en;q=0.8",
        ]
        return URLSession(configuration: cfg)
    }()

    static func searchWithFallback(query: MediaSearchQuery) async throws -> (results: [OnlineSubtitleResult], note: String?) {
        var lastNote: String?
        for keyword in query.keywords {
            let (results, note) = try await searchWithFallback(keyword: keyword)
            lastNote = note ?? lastNote
            if !results.isEmpty {
                return (rank(results, query: query), note)
            }
        }
        return ([], lastNote)
    }

    static func searchProvider(_ provider: OnlineSubtitleProvider, query: MediaSearchQuery) async throws -> [OnlineSubtitleResult] {
        for keyword in query.keywords {
            let results: [OnlineSubtitleResult]
            switch provider {
            case .xunlei:
                results = try await searchXunlei(keyword: keyword)
            case .subtitleCat:
                results = try await searchSubtitleCat(keyword: keyword)
            }
            if !results.isEmpty {
                return rank(results, query: query)
            }
        }
        return []
    }

    /// Download pick and save as `{stem}.zh.srt` next to media (Win parity).
    static func downloadAndSave(pick: OnlineSubtitleResult, mediaPath: String) async throws -> String {
        let bytes: Data
        if let direct = pick.directUrl, !direct.isEmpty {
            bytes = try await getData(url: direct)
        } else {
            bytes = try await downloadCatSubtitle(detailPath: pick.detailPath)
        }
        guard looksLikeSubtitle(bytes) else {
            throw OnlineSubtitleError.invalidContent
        }
        let mediaURL = URL(fileURLWithPath: mediaPath)
        let dir = mediaURL.deletingLastPathComponent()
        let stem = mediaURL.deletingPathExtension().lastPathComponent
        let out = dir.appendingPathComponent("\(stem).zh.srt")
        try bytes.write(to: out, options: .atomic)
        return out.path
    }

    // MARK: - Search

    private static func searchWithFallback(keyword: String) async throws -> ([OnlineSubtitleResult], String?) {
        var catError: Error?
        do {
            let cat = try await searchSubtitleCat(keyword: keyword)
            if !cat.isEmpty { return (cat, nil) }
        } catch {
            catError = error
        }

        do {
            let xunlei = try await searchXunlei(keyword: keyword)
            if !xunlei.isEmpty {
                let note = catError == nil
                    ? "SubtitleCat 无结果 · 已改用迅雷字幕库"
                    : "SubtitleCat 不可达 · 已改用迅雷字幕库"
                return (xunlei, note)
            }
        } catch {
            if let catError {
                throw OnlineSubtitleError.bothFailed(cat: catError, xunlei: error)
            }
            throw error
        }

        if let catError { throw catError }
        return ([], nil)
    }

    private static func searchXunlei(keyword: String) async throws -> [OnlineSubtitleResult] {
        let encoded = keyword.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? keyword
        let url = "\(xunleiAPI)?gcid=&cid=&name=\(encoded)"
        let data = try await getData(url: url)
        guard let root = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              let arr = root["data"] as? [[String: Any]]
        else { return [] }

        var list: [OnlineSubtitleResult] = []
        var seen = Set<String>()
        for item in arr {
            guard let direct = item["url"] as? String, !direct.isEmpty, seen.insert(direct).inserted else {
                continue
            }
            let ext = ((item["ext"] as? String) ?? "srt").lowercased()
            guard ["srt", "ass", "ssa", "vtt"].contains(ext) else { continue }
            var name = (item["name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            if name.isEmpty { name = "\(keyword).\(ext)" }
            let extra = (item["extra_name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let title = extra.isEmpty ? name : "\(name) \(extra)"
            list.append(OnlineSubtitleResult(
                title: title,
                detailPath: direct,
                size: "",
                downloads: 0,
                source: "迅雷",
                directUrl: direct
            ))
        }
        return list
    }

    private static func searchSubtitleCat(keyword: String) async throws -> [OnlineSubtitleResult] {
        let encoded = keyword.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? keyword
        var lastError: Error?
        for host in catHosts {
            let url = "https://\(host)/index.php?search=\(encoded)"
            do {
                let html = try await getString(url: url)
                let parsed = parseCatSearchHTML(html)
                if !parsed.isEmpty { return parsed }
            } catch {
                lastError = error
            }
        }
        if let lastError { throw lastError }
        return []
    }

    private static func parseCatSearchHTML(_ html: String) -> [OnlineSubtitleResult] {
        // href="subs/….html">Title
        let pattern = #"href\s*=\s*[\"'](subs/[^\"']+\.html)[\"'][^>]*>([^<]*)"#
        guard let regex = try? NSRegularExpression(pattern: pattern, options: .caseInsensitive) else {
            return []
        }
        let ns = html as NSString
        let matches = regex.matches(in: html, range: NSRange(location: 0, length: ns.length))
        var list: [OnlineSubtitleResult] = []
        var seen = Set<String>()
        for m in matches {
            guard m.numberOfRanges >= 3 else { continue }
            let path = ns.substring(with: m.range(at: 1))
            let title = ns.substring(with: m.range(at: 2))
                .trimmingCharacters(in: .whitespacesAndNewlines)
            guard !path.isEmpty, !title.isEmpty, seen.insert(path).inserted else { continue }
            let after = ns.substring(from: m.range.location + m.range.length)
            let snippet = String(after.prefix(280))
            let size = firstMatch(snippet, pattern: #"SIZE\s*([\d.]+\s*[KMG]?B)"#) ?? ""
            let downloads = Int(firstMatch(snippet, pattern: #"(\d+)\s*downloads?"#) ?? "") ?? 0
            list.append(OnlineSubtitleResult(
                title: title,
                detailPath: path,
                size: size,
                downloads: downloads,
                source: "SubtitleCat",
                directUrl: nil
            ))
        }
        return list
    }

    private static func downloadCatSubtitle(detailPath: String) async throws -> Data {
        let path = detailPath.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        var lastError: Error?
        for host in catHosts {
            do {
                let detailURL = "https://\(host)/\(path)"
                let html = try await getString(url: detailURL)
                if let srt = pickCatSrtHref(from: html) {
                    let srtURL = srt.hasPrefix("http") ? srt : "https://\(host)/\(srt.trimmingCharacters(in: CharacterSet(charactersIn: "/")))"
                    return try await getData(url: srtURL)
                }
            } catch {
                lastError = error
            }
        }
        throw lastError ?? OnlineSubtitleError.notFound
    }

    private static func pickCatSrtHref(from html: String) -> String? {
        let preferred = [
            #"href\s*=\s*[\"'](/?subs/[^\"']*-zh-(?:CN|TW)\.srt)[\"']"#,
            #"href\s*=\s*[\"'](/?subs/[^\"']+\.srt)[\"']"#,
        ]
        for pattern in preferred {
            if let hit = firstMatch(html, pattern: pattern) { return hit }
        }
        // download_zh-CN style anchors
        if let hit = firstMatch(
            html,
            pattern: #"<a[^>]+id\s*=\s*[\"']download_(?:zh-CN|zh-TW|zh|chi|zho|chs|cht)[\"'][^>]+href\s*=\s*[\"']([^\"']+)[\"']"#
        ) {
            return hit
        }
        return nil
    }

    // MARK: - Rank / helpers

    private static func rank(_ results: [OnlineSubtitleResult], query: MediaSearchQuery) -> [OnlineSubtitleResult] {
        let code = query.catalogCode ?? ""
        let primary = query.primary
        return results
            .map { r in
                var copy = r
                copy.score = score(r, code: code, primary: primary)
                return copy
            }
            .sorted {
                if $0.score != $1.score { return $0.score > $1.score }
                return $0.downloads > $1.downloads
            }
            .prefix(40)
            .map { $0 }
    }

    private static func score(_ r: OnlineSubtitleResult, code: String, primary: String) -> Int {
        var s = 0
        let title = r.title
        if !code.isEmpty {
            let compact = code.replacingOccurrences(of: "-", with: "")
            if title.range(of: code, options: .caseInsensitive) != nil
                || title.replacingOccurrences(of: "-", with: "")
                    .range(of: compact, options: .caseInsensitive) != nil
            {
                s += 120
            }
        }
        if !primary.isEmpty, title.range(of: primary, options: .caseInsensitive) != nil {
            s += 40
        }
        let lower = title.lowercased()
        if lower.contains("zh") || lower.contains("chs") || lower.contains("cht")
            || lower.contains("chinese") || lower.contains("简") || lower.contains("繁")
        {
            s += 35
        }
        return s
    }

    private static func looksLikeSubtitle(_ data: Data) -> Bool {
        guard data.count > 40 else { return false }
        if let text = String(data: data.prefix(512), encoding: .utf8)
            ?? String(data: data.prefix(512), encoding: .isoLatin1)
        {
            let t = text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            if t.hasPrefix("<!doctype") || t.hasPrefix("<html") || t.hasPrefix("{") {
                return false
            }
            if t.contains("-->") || t.contains("[script") || t.contains("dialogue:") {
                return true
            }
            // SRT-ish: digit line then timestamp
            if text.range(of: #"\d+\s*\r?\n\d{2}:\d{2}:\d{2}"#, options: .regularExpression) != nil {
                return true
            }
        }
        return data.count > 200
    }

    private static func getData(url: String) async throws -> Data {
        guard let u = URL(string: url) else { throw OnlineSubtitleError.badURL }
        var req = URLRequest(url: u)
        req.setValue(ua, forHTTPHeaderField: "User-Agent")
        let (data, resp) = try await session.data(for: req)
        if let http = resp as? HTTPURLResponse, !(200...299).contains(http.statusCode) {
            throw OnlineSubtitleError.httpStatus(http.statusCode)
        }
        return data
    }

    private static func getString(url: String) async throws -> String {
        let data = try await getData(url: url)
        return String(data: data, encoding: .utf8)
            ?? String(data: data, encoding: .isoLatin1)
            ?? ""
    }

    private static func firstMatch(_ text: String, pattern: String) -> String? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: .caseInsensitive) else {
            return nil
        }
        let ns = text as NSString
        guard let m = regex.firstMatch(in: text, range: NSRange(location: 0, length: ns.length)),
              m.numberOfRanges >= 2
        else { return nil }
        return ns.substring(with: m.range(at: 1))
    }
}

enum OnlineSubtitleError: LocalizedError {
    case badURL
    case notFound
    case invalidContent
    case httpStatus(Int)
    case bothFailed(cat: Error, xunlei: Error)

    var errorDescription: String? {
        switch self {
        case .badURL: return "无效的字幕地址"
        case .notFound: return "未找到可下载的字幕文件"
        case .invalidContent: return "下载内容不是有效字幕文件"
        case .httpStatus(let code): return "HTTP \(code)"
        case .bothFailed(let cat, let xunlei):
            return "SubtitleCat：\(cat.localizedDescription)；迅雷：\(xunlei.localizedDescription)"
        }
    }
}
