using TransubPlayer.Core.Subtitles;

namespace TransubPlayer.Core.Mt;

/// <summary>Select cues still missing translation for a batched MT call.</summary>
public static class MtPendingBatch
{
    public static List<SubtitleCue> TakeUntranslated(IReadOnlyList<SubtitleCue> cues, int maxCount)
    {
        if (maxCount <= 0 || cues.Count == 0) return [];
        var pending = new List<SubtitleCue>();
        for (var i = cues.Count - 1; i >= 0 && pending.Count < maxCount; i--)
        {
            if (string.IsNullOrWhiteSpace(cues[i].Zh))
                pending.Add(cues[i]);
        }
        pending.Reverse();
        return pending;
    }
}
