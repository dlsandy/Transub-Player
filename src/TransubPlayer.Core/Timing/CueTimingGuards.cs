namespace TransubPlayer.Core.Timing;

/// <summary>Catastrophe rollback + word-stamp collapse detection.</summary>
public static class CueTimingGuards
{
    /// <summary>
    /// True when snaps made the timeline worse (mass same-start, dense overlap, broken order).
    /// Mirrors Transub3 <c>snapsLookCatastrophic</c>.
    /// </summary>
    public static bool SnapsLookCatastrophic(
        IReadOnlyList<TimingCue> before,
        IReadOnlyList<TimingCue> after,
        int snapChanged)
    {
        if (snapChanged <= 0 || after.Count < 8) return false;

        if (HasBrokenTimeline(after) && !HasBrokenTimeline(before))
            return true;

        if (HasMassZeroStartPile(after) && !HasMassZeroStartPile(before))
            return true;

        var afterShare = MaxStartShare(after);
        var beforeShare = MaxStartShare(before);
        if (afterShare >= 0.5 && beforeShare < 0.35)
            return true;

        var overlaps = 0;
        var pairs = 0;
        for (var i = 1; i < after.Count; i++)
        {
            var prevEnd = after[i - 1].End;
            var curStart = after[i].Start;
            pairs++;
            // 40 ms tolerance in Transub3; use seconds.
            if (curStart < prevEnd - 0.040)
                overlaps++;
        }
        if (pairs >= 8 && overlaps / (double)pairs > 0.4)
            return true;

        return false;
    }

    public static bool HasBrokenTimeline(IReadOnlyList<TimingCue> cues)
    {
        for (var i = 0; i < cues.Count; i++)
        {
            if (!(cues[i].End > cues[i].Start + 0.02)) return true;
            if (i > 0 && cues[i].Start + 0.5 < cues[i - 1].Start)
                return true;
        }
        return false;
    }

    public static bool HasMassZeroStartPile(IReadOnlyList<TimingCue> cues)
    {
        if (cues.Count < 6) return false;
        var zeros = 0;
        foreach (var c in cues)
        {
            if (Math.Abs(c.Start) < 0.05)
                zeros++;
        }
        return zeros / (double)cues.Count >= 0.45;
    }

    public static double MaxStartShare(IReadOnlyList<TimingCue> cues)
    {
        if (cues.Count == 0) return 0;
        var counts = new Dictionary<int, int>();
        var max = 0;
        foreach (var c in cues)
        {
            var key = (int)Math.Round(c.Start * 1000.0);
            counts.TryGetValue(key, out var n);
            n++;
            counts[key] = n;
            if (n > max) max = n;
        }
        return max / (double)cues.Count;
    }
}

/// <summary>
/// Drop collapsed word/char stamps (high CPS / tiny spread) — trust segment/VAD times.
/// Mirrors Transub3 <c>stamps_look_collapsed</c>.
/// </summary>
public static class WordStampCollapse
{
    public static bool LooksCollapsed(
        IReadOnlyList<WordStamp> stamps,
        double islandSpanSec,
        string? transcript)
    {
        if (stamps.Count == 0) return false;
        var t0 = stamps[0].Start;
        var t1 = stamps[^1].End;
        if (!(t1 >= t0)) return true;

        var spoken = Math.Max(0, t1 - t0);
        var chars = AsrEdgeSnap.TextCharLen(transcript);
        if (chars <= 0)
        {
            chars = 0;
            foreach (var w in stamps)
                chars += AsrEdgeSnap.TextCharLen(w.Text);
        }

        var cps = chars / Math.Max(0.05, spoken);
        if (cps > 40) return true;
        if (spoken < 0.12 && chars >= 12) return true;
        if (islandSpanSec > 0.5 && spoken < islandSpanSec * 0.15 && chars >= 8)
            return true;
        return false;
    }

    /// <summary>Clear word stamps on cues that look collapsed; returns how many cleared.</summary>
    public static int ClearCollapsed(IList<TimingCue> cues)
    {
        var cleared = 0;
        foreach (var cue in cues)
        {
            if (cue.Words is null || cue.Words.Count == 0) continue;
            var span = Math.Max(0.05, cue.End - cue.Start);
            if (!LooksCollapsed(cue.Words, span, cue.Text)) continue;
            cue.Words = null;
            cleared++;
        }
        return cleared;
    }
}
