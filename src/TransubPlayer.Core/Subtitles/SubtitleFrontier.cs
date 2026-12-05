namespace TransubPlayer.Core.Subtitles;

/// <summary>Coverage frontiers for protocol events and UI progress.</summary>
public static class SubtitleFrontier
{
    public static double SourceCoveredThrough(IReadOnlyList<SubtitleCue> cues, double fallbackSeconds)
        => cues.Count == 0 ? fallbackSeconds : cues.Max(c => c.End);

    public static double? TranslatedCoveredThrough(IReadOnlyList<SubtitleCue> cues)
    {
        double? max = null;
        foreach (var c in cues)
        {
            if (string.IsNullOrWhiteSpace(c.Zh)) continue;
            max = max is null ? c.End : Math.Max(max.Value, c.End);
        }
        return max;
    }

    public static bool HasTranslated(IReadOnlyList<SubtitleCue> cues)
    {
        foreach (var c in cues)
        {
            if (!string.IsNullOrWhiteSpace(c.Zh))
                return true;
        }
        return false;
    }
}
