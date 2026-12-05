using System.Text.RegularExpressions;

namespace TransubPlayer.Core.Mt;

/// <summary>Parse <c>N|text</c> (and common punctuation variants) from OpenAI-compatible MT replies.</summary>
public static partial class NumberedMtResponseParser
{
    private static readonly Regex NumberedLine = NumberedLineRegex();

    public static IReadOnlyList<string> ParseToList(string raw, int expectedCount)
    {
        var map = ParseToMap(raw, expectedCount);
        var output = new List<string>(expectedCount);
        for (var i = 1; i <= expectedCount; i++)
            output.Add(map.TryGetValue(i, out var t) ? t : "");
        return output;
    }

    public static Dictionary<int, string> ParseToMap(string raw, int expectedCount)
    {
        var map = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(raw) || expectedCount <= 0)
            return map;

        var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            var m = NumberedLine.Match(line);
            if (!m.Success) continue;
            if (!int.TryParse(m.Groups[1].Value, out var n)) continue;
            if (n < 1 || n > expectedCount) continue;
            var text = m.Groups[2].Value.Trim();
            if (text.Length == 0) continue;
            map[n] = text;
        }

        if (map.Count == 0 && lines.Length > 0)
        {
            var take = Math.Min(expectedCount, lines.Length);
            for (var i = 0; i < take; i++)
            {
                var t = lines[i].Trim();
                if (t.Length == 0) continue;
                map[i + 1] = t;
            }
        }

        return map;
    }

    [GeneratedRegex(@"^\s*(?:#?\s*)?(\d+)\s*[|．.、:：\-)]\s*(.+?)\s*$")]
    private static partial Regex NumberedLineRegex();
}
