namespace TransubPlayer.Core.Timing;

/// <summary>
/// Orchestrates post-ASR timing polish for one extract window:
/// word-stamp collapse → PCM valley sentence split → tighten-only edge snap → catastrophe rollback → island clamp.
/// </summary>
public static class CueTimingPolish
{
    public sealed class Result
    {
        public IReadOnlyList<TimingCue> Cues { get; init; } = Array.Empty<TimingCue>();
        public bool Applied { get; init; }
        public int SplitCount { get; init; }
        public int SnapCount { get; init; }
        public int CollapseCleared { get; init; }
        public bool RolledBack { get; init; }
        public string Summary { get; init; } = "";
    }

    public static Result PolishWindow(
        IReadOnlyList<TimingCue> windowCues,
        ReadOnlySpan<short> pcm,
        TimingPolishOptions options)
    {
        if (!TimingPolishOptions.ShouldRun(options.Mode) || windowCues.Count == 0)
        {
            return new Result
            {
                Cues = CloneAll(windowCues),
                Applied = false,
                Summary = "skip",
            };
        }

        if (pcm.Length < options.SampleRate / 10)
        {
            return new Result
            {
                Cues = CloneAll(windowCues),
                Applied = false,
                Summary = "pcm_short",
            };
        }

        var working = CloneAll(windowCues);
        ClampToIsland(working, options.WindowStartSec, options.WindowEndSec);

        var collapseCleared = WordStampCollapse.ClearCollapsed(working);

        var afterSplit = AcousticSentenceSplit.ApplySplits(
            working,
            pcm,
            options.WindowStartSec,
            options.SoftProfile,
            options.MaxSentenceSplits,
            out var splitCount);

        var beforeSnap = CloneAll(afterSplit);
        var clamp = AsrEdgeSnap.SnapClampOptions.ForProfile(options.SoftProfile);
        var candidateIdx = AsrEdgeSnap.SelectCandidateIndexes(
            afterSplit, options.SoftProfile, options.MaxStartSnaps);

        var snaps = new List<AsrEdgeSnap.SnapResult>();
        foreach (var idx in candidateIdx)
        {
            var cue = afterSplit[idx];
            double? prev = idx > 0 ? afterSplit[idx - 1].End : options.WindowStartSec;
            double? next = idx < afterSplit.Count - 1 ? afterSplit[idx + 1].Start : options.WindowEndSec;
            var startOnly = AsrEdgeSnap.IsPunctOrMoanHeavy(cue.Text);
            var opts = new AsrEdgeSnap.SnapClampOptions
            {
                SoftProfile = clamp.SoftProfile,
                HeadPadSec = clamp.HeadPadSec,
                TailPadSec = clamp.TailPadSec,
                MinDurSec = clamp.MinDurSec,
                MinShiftSec = clamp.MinShiftSec,
                MaxShiftSec = clamp.MaxShiftSec,
                SilenceThrFactor = clamp.SilenceThrFactor,
                StartOnly = startOnly,
            };
            snaps.Add(AsrEdgeSnap.ProposeTighten(
                cue,
                idx,
                pcm,
                options.WindowStartSec,
                options.WindowEndSec,
                opts,
                prev,
                next));
        }

        var (afterSnap, snapChanged) = AsrEdgeSnap.ApplySnaps(afterSplit, snaps);
        ClampToIsland(afterSnap, options.WindowStartSec, options.WindowEndSec);

        var rolledBack = false;
        List<TimingCue> final;
        if (CueTimingGuards.SnapsLookCatastrophic(beforeSnap, afterSnap, snapChanged))
        {
            final = beforeSnap;
            snapChanged = 0;
            rolledBack = true;
        }
        else
        {
            final = afterSnap;
        }

        var applied = splitCount > 0 || snapChanged > 0 || collapseCleared > 0;
        return new Result
        {
            Cues = final,
            Applied = applied,
            SplitCount = splitCount,
            SnapCount = snapChanged,
            CollapseCleared = collapseCleared,
            RolledBack = rolledBack,
            Summary = rolledBack
                ? $"rollback splits={splitCount}"
                : $"splits={splitCount} snaps={snapChanged} collapse={collapseCleared}",
        };
    }

    public static void ClampToIsland(IList<TimingCue> cues, double windowStart, double windowEnd)
    {
        var lo = Math.Min(windowStart, windowEnd);
        var hi = Math.Max(windowStart, windowEnd);
        foreach (var c in cues)
        {
            c.Start = Math.Clamp(c.Start, lo, hi);
            c.End = Math.Clamp(c.End, lo, hi);
            if (c.End < c.Start + 0.05)
                c.End = Math.Min(hi, c.Start + 0.2);
        }
    }

    private static List<TimingCue> CloneAll(IReadOnlyList<TimingCue> cues)
        => cues.Select(c => new TimingCue
        {
            Start = c.Start,
            End = c.End,
            Text = c.Text,
            Words = c.Words is null ? null : new List<WordStamp>(c.Words),
        }).ToList();
}
