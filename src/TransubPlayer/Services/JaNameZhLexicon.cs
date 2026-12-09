using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransubPlayer.Services;

/// <summary>
/// Public JA reading → preferred ZH name table (e.g. キラ→吉良).
/// Applied post-MT when the Japanese source mentions the reading.
/// </summary>
internal static class JaNameZhLexicon
{
    private static readonly object Gate = new();
    private static NameRule[]? _rules;
    private static string? _loadedFrom;

    public static void Invalidate()
    {
        lock (Gate)
        {
            _rules = null;
            _loadedFrom = null;
        }
    }

    public static string? LoadedFromPath
    {
        get
        {
            EnsureLoaded();
            return _loadedFrom;
        }
    }

    public static int RuleCount
    {
        get
        {
            EnsureLoaded();
            return _rules?.Length ?? 0;
        }
    }

    /// <summary>
    /// When <paramref name="source"/> contains a listed JA reading, force preferred ZH
    /// (replace wrong aliases and leftover kana).
    /// </summary>
    public static string Apply(string zh, string source)
    {
        var cur = zh ?? "";
        var src = source ?? "";
        if (cur.Length == 0 || src.Length == 0) return cur;

        EnsureLoaded();
        var rules = _rules;
        if (rules is null || rules.Length == 0) return cur;

        foreach (var rule in rules)
        {
            if (!SourceMentions(src, rule.JaReadings)) continue;
            foreach (var from in rule.ReplaceFrom)
            {
                if (from.Length == 0 || string.Equals(from, rule.Zh, StringComparison.Ordinal))
                    continue;
                if (cur.Contains(from, StringComparison.Ordinal))
                    cur = cur.Replace(from, rule.Zh, StringComparison.Ordinal);
                else if (IsAsciiWord(from) && cur.Contains(from, StringComparison.OrdinalIgnoreCase))
                    cur = Regex.Replace(cur, $@"\b{Regex.Escape(from)}\b", rule.Zh, RegexOptions.IgnoreCase);
            }
        }

        return cur;
    }

    private static bool IsAsciiWord(string term)
        => Regex.IsMatch(term, @"^[A-Za-z][A-Za-z0-9_'’\-]*$");

    /// <summary>
    /// True when source contains a reading as a name token — not キラキラ / キラー-only.
    /// Short readings (≤2 mora) need honorific or bare-token boundaries.
    /// </summary>
    internal static bool SourceMentions(string source, IReadOnlyList<string> readings)
    {
        foreach (var ja in readings)
        {
            if (ja.Length == 0) continue;
            if (!source.Contains(ja, StringComparison.Ordinal)) continue;

            // Skip only spans that are the doubled form (キラキラ), not the whole line.
            if (IsOnlyInsideDoubledForm(source, ja))
                continue;

            if (ja.Length <= 3 && source.Contains(ja + "ー", StringComparison.Ordinal))
            {
                var stripped = source.Replace(ja + "ー", "\u0000", StringComparison.Ordinal);
                if (!stripped.Contains(ja, StringComparison.Ordinal)) continue;
            }

            if (ja.Length <= 2)
            {
                var esc = Regex.Escape(ja);
                if (Regex.IsMatch(source, esc + @"(?:さん|くん|ちゃん|君|様|氏)"))
                    return true;
                if (Regex.IsMatch(source, @"(?:^|[\s　、。！？!?\u30fb・])" + esc + @"(?:$|[\s　、。！？!?\u30fb・])"))
                    return true;
                continue;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// True when every occurrence of <paramref name="ja"/> is only as half of <c>ja+ja</c>
    /// (e.g. キラキラ) — a separate bare キラ elsewhere still counts as a mention.
    /// </summary>
    private static bool IsOnlyInsideDoubledForm(string source, string ja)
    {
        var doubled = ja + ja;
        if (!source.Contains(doubled, StringComparison.Ordinal))
            return false;

        // Mask doubled spans, then see if a bare reading remains.
        var masked = source.Replace(doubled, new string('\u0000', doubled.Length), StringComparison.Ordinal);
        return !masked.Contains(ja, StringComparison.Ordinal);
    }

    private static void EnsureLoaded()
    {
        if (_rules is not null) return;
        lock (Gate)
        {
            if (_rules is not null) return;
            foreach (var path in CandidatePaths())
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                    var list = new List<NameRule>();
                    foreach (var row in doc.RootElement.EnumerateArray())
                    {
                        var zh = row.TryGetProperty("zh", out var z) ? (z.GetString() ?? "").Trim() : "";
                        if (zh.Length == 0) continue;

                        var ja = new List<string>();
                        if (row.TryGetProperty("ja", out var jaEl))
                        {
                            if (jaEl.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var x in jaEl.EnumerateArray())
                                {
                                    var s = (x.GetString() ?? "").Trim();
                                    if (s.Length > 0) ja.Add(s);
                                }
                            }
                            else if (jaEl.ValueKind == JsonValueKind.String)
                            {
                                var s = (jaEl.GetString() ?? "").Trim();
                                if (s.Length > 0) ja.Add(s);
                            }
                        }

                        if (ja.Count == 0) continue;
                        ja = ja.Distinct(StringComparer.Ordinal)
                            .OrderByDescending(s => s.Length)
                            .ToList();

                        var aliases = new List<string>();
                        if (row.TryGetProperty("aliases", out var al) && al.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var a in al.EnumerateArray())
                            {
                                var s = (a.GetString() ?? "").Trim();
                                if (s.Length == 0) continue;
                                if (string.Equals(s, zh, StringComparison.Ordinal)) continue;
                                aliases.Add(s);
                            }
                        }

                        var replaceFrom = aliases
                            .Concat(ja)
                            .Distinct(StringComparer.Ordinal)
                            .OrderByDescending(s => s.Length)
                            .ToArray();
                        list.Add(new NameRule(ja.ToArray(), zh, replaceFrom));
                    }

                    if (list.Count == 0) continue;
                    // Longer JA readings first so サクラギ wins over サクラ if both added later.
                    list.Sort((a, b) =>
                    {
                        var maxA = a.JaReadings.Count == 0 ? 0 : a.JaReadings.Max(x => x.Length);
                        var maxB = b.JaReadings.Count == 0 ? 0 : b.JaReadings.Max(x => x.Length);
                        return maxB.CompareTo(maxA);
                    });
                    _rules = list.ToArray();
                    _loadedFrom = path;
                    return;
                }
                catch
                {
                    // try next
                }
            }

            _rules = [];
            _loadedFrom = null;
        }
    }

    private static IEnumerable<string> CandidatePaths()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "Assets", "ja-name-zh-fixes.json");
        yield return Path.Combine(AppContext.BaseDirectory, "ja-name-zh-fixes.json");
        yield return Path.Combine(AppPaths.ProjectRoot, "src", "TransubPlayer", "Assets", "ja-name-zh-fixes.json");
        yield return Path.Combine(AppPaths.AppDataDir, "ja-name-zh-fixes.json");
    }

    private sealed record NameRule(
        IReadOnlyList<string> JaReadings,
        string Zh,
        string[] ReplaceFrom);
}
