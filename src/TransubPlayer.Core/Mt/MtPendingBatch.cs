using TransubPlayer.Core.Subtitles;

namespace TransubPlayer.Core.Mt;

/// <summary>Select cues still missing translation for a batched MT call (oldest-first).</summary>
public static class MtPendingBatch
{
    public static List<SubtitleCue> TakeUntranslated(IReadOnlyList<SubtitleCue> cues, int maxCount)
    {
        if (maxCount <= 0 || cues.Count == 0) return [];
        var pending = new List<SubtitleCue>(Math.Min(maxCount, cues.Count));
        foreach (var c in cues)
        {
            if (!string.IsNullOrWhiteSpace(c.Zh)) continue;
            pending.Add(c);
            if (pending.Count >= maxCount) break;
        }
        return pending;
    }
}
