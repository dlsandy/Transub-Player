using System.Text.RegularExpressions;

namespace TransubPlayer.Core.Mt;

/// <summary>Drop model CoT / &lt;think&gt; blocks before numbered MT parsing.</summary>
public static partial class MtReasoningStripper
{
    public static string Strip(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return raw ?? "";
        var s = ThinkBlockRegex().Replace(raw, "");
        var open = s.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (open >= 0)
            s = s[..open];
        s = ThinkTagRegex().Replace(s, "");
        return s.Trim();
    }

    [GeneratedRegex(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlockRegex();

    [GeneratedRegex(@"</?think>", RegexOptions.IgnoreCase)]
    private static partial Regex ThinkTagRegex();
}
