using System.Text.RegularExpressions;

namespace TransubPlayer.Services;

/// <summary>
/// Preview-path ASR hallucination cleanup tuned against Dec-2026 turbo batches
/// (end-card spam, punctuated phrase loops, Latin debris in JA lines).
/// </summary>
internal static class AsrHallucinationCleanup
{
    /// <summary>
    /// YouTube / credit-roll phrases Whisper invents in soft / silent stretches.
    /// Exact or near-exact cue match → drop the whole cue.
    /// </summary>
    private static readonly Regex EndCardCue = new(
        @"^(?:ご視聴ありがとうございました|ご視聴頂きありがとうございました|ご視聴いただきありがとうございました|" +
        @"最後までご視聴ありがとうございました|最後までよろしくお願い(?:いた)?します|" +
        @"チャンネル登録をお願い(?:いた)?します|高評価よろしくお願いします|" +
        @"ご視聴ありがとうござい?ます)[。．!！?？\s]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>「すごい、すごい、すごい」/ spaced token loops with Japanese commas.</summary>
    private static readonly Regex PunctTokenLoop = new(
        @"(\S{1,16})(?:[\s\u3000、，,]+?\1){3,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Longer phrase loops:「お腹が…のが、お腹が…のが、お腹が…」.</summary>
    private static readonly Regex PhraseLoop = new(
        @"(.{5,28}?)(?:[\s\u3000、，,]+?\1){2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Isolated Latin debris in JA-majority lines (terrorism / First / steam),
    /// but keep glued loanwords like Twitterで.
    /// </summary>
    private static readonly Regex IsolatedLatin = new(
        @"(?:^|[\s\u3000、，,。．！!？?])([A-Za-z]{4,})(?=[\s\u3000、，,。．！!？?]|$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Clean(string text)
    {
        var cur = (text ?? "").Trim();
        if (cur.Length == 0) return "";

        if (EndCardCue.IsMatch(cur))
            return "";

        cur = CollapseLoops(cur);
        if (cur.Length == 0) return "";

        cur = StripIsolatedLatinInJa(cur);
        cur = cur.Trim('、', '，', ',', ' ', '\t', '\u3000', '。', '.');
        return cur.Trim();
    }

    /// <summary>True when the cue is a pure end-card hallucination.</summary>
    public static bool IsEndCardHallucination(string? text)
        => !string.IsNullOrWhiteSpace(text) && EndCardCue.IsMatch(text.Trim());

    private static string CollapseLoops(string text)
    {
        var cur = text;
        // Longer phrase first so short token loops do not nibble the unit.
        for (var i = 0; i < 3; i++)
        {
            var next = PhraseLoop.Replace(cur, m =>
            {
                var unit = m.Groups[1].Value.Trim();
                return unit.Length < 5 ? m.Value : unit;
            });
            if (next == cur) break;
            cur = next;
        }

        cur = PunctTokenLoop.Replace(cur, m => m.Groups[1].Value);

        return Regex.Replace(cur, @"[\s\u3000、，,]{2,}", "、").Trim('、', '，', ',', ' ', '\t', '\u3000');
    }

    private static string StripIsolatedLatinInJa(string text)
    {
        var kana = Regex.Matches(text, @"[\u3040-\u30ff]").Count;
        var han = Regex.Matches(text, @"[\u4e00-\u9fff]").Count;
        var latin = Regex.Matches(text, @"[A-Za-z]").Count;
        if (kana + han < 2) return text;
        if (latin == 0) return text;
        // Pure / mostly-English lines: leave alone. Short JA + one English debris: scrub.
        if (kana + han < 4 && latin >= 12 && latin > (kana + han) * 3)
            return text;

        var cur = IsolatedLatin.Replace(text, m =>
        {
            var word = m.Groups[1].Value;
            var leadLen = m.Value.Length - word.Length;
            return leadLen > 0 ? m.Value[..leadLen].TrimEnd() : "";
        });
        return Regex.Replace(cur, @"[\s\u3000]{2,}", " ").Trim();
    }
}
