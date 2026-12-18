namespace TransubPlayer.Core.Subtitles;

/// <summary>Coverage frontiers for protocol events and UI progress.</summary>
public static class SubtitleFrontier
{
    public static double SourceCoveredThrough(IReadOnlyList<SubtitleCue> cues, double fallbackSeconds)
        => cues.Count == 0 ? fallbackSeconds : cues.Max(c => c.End);

    /// <summary>
    /// Contiguous translated prefix end (stops at the first cue still missing Zh).
    /// Avoids jumping the zh frontier to the tail while earlier lines are still source-only.
    /// </summary>
    public static double? TranslatedCoveredThrough(IReadOnlyList<SubtitleCue> cues)
    {
        double? end = null;
        foreach (var c in cues)
        {
            if (string.IsNullOrWhiteSpace(c.Zh))
                break;
            end = c.End;
        }
        return end;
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
