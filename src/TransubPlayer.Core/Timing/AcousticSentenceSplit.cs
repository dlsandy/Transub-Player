using System.Text.RegularExpressions;

namespace TransubPlayer.Core.Timing;

/// <summary>
/// PCM-valley sentence split near legal punctuation (Transub3 Tier-1; no metronome ASR).
/// </summary>
public static class AcousticSentenceSplit
{
    public const double SoftMinDurSec = 4.0;
    public const double OtherMinDurSec = 5.5;
    public const double ValleyWindowSec = 0.450;
    public const double MinValleyDepth = 0.45;
    public const double MinSideSec = 0.400;

    public readonly record struct LegalCut(int Index, string Kind);

    public readonly record struct SplitPlan(int CutIndex, double MidSec, double Depth);

    public static string BareText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return Regex.Replace(
            text,
            @"[\s。．！？\?!…、，,～~ー\-—「」『』（）()【】\[\]・.]+",
            "",
            RegexOptions.CultureInvariant);
    }

    public static bool IsOrphanFragment(string? text)
    {
        var bare = BareText(text);
        if (bare.Length <= 1) return true;
        return Regex.IsMatch(
            bare,
            @"^(?:うん+|はい+|ええ+|えっ+|え+|あっ+|ああ+|はぁ+|はっ+|んっ+|んん+|ふぁ+|ふっ+|ひゃ+)$",
            RegexOptions.CultureInvariant);
    }

    public static IReadOnlyList<LegalCut> ListLegalCuts(string? text)
    {
        var t = text ?? "";
        var cuts = new List<LegalCut>();
        foreach (Match match in Regex.Matches(t, @"\.{3}|[。．！？\?!…]|[、，,]|[）)」』】]", RegexOptions.CultureInvariant))
        {
            var token = match.Value;
            var index = match.Index + token.Length;
            var kind = "sentence";
            if (token is "…" or "...") kind = "ellipsis";
            else if (Regex.IsMatch(token, @"[、，,]")) kind = "comma";
            else if (Regex.IsMatch(token, @"[）)」』】]")) kind = "closer";

            var left = t[..index].Trim();
            var right = t[index..].Trim();
            var minBare = kind switch
            {
                "comma" or "ellipsis" => 8,
                "closer" => 6,
                _ => 4,
            };
            if (left.Length == 0 || right.Length == 0) continue;
            if (IsOrphanFragment(left) || IsOrphanFragment(right)) continue;
            if (BareText(left).Length < minBare || BareText(right).Length < minBare) continue;
            cuts.Add(new LegalCut(index, kind));
        }
        return cuts;
    }

    public static double CutPriorSec(TimingCue cue, int cutIndex, int textLength)
    {
        var dur = cue.End - cue.Start;
        if (!(dur > 0)) return cue.Start;
        var len = Math.Max(1, textLength);
        var ratio = Math.Clamp(cutIndex / (double)len, 0.02, 0.98);
        return cue.Start + dur * ratio;
    }

    public static double? ClampSplitSec(double start, double end, double mid)
    {
        if (!(end - start >= MinSideSec * 2)) return null;
        if (mid < start + MinSideSec || mid > end - MinSideSec) return null;
        return mid;
    }

    public static IReadOnlyList<int> SelectCandidateIndexes(
        IReadOnlyList<TimingCue> cues,
        bool soft,
        int maxSplits = 24)
    {
        var max = Math.Clamp(maxSplits, 1, 48);
        var minDur = soft ? SoftMinDurSec : OtherMinDurSec;
        var ranked = new List<(int Index, double Dur)>();
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            var text = (cue.Text ?? "").Trim();
            if (text.Length == 0) continue;
            if (cue.End - cue.Start < minDur) continue;
            if (ListLegalCuts(text).Count == 0) continue;
            ranked.Add((i, cue.End - cue.Start));
        }
        ranked.Sort(static (a, b) => b.Dur.CompareTo(a.Dur));
        return ranked.Take(max).Select(r => r.Index).ToList();
    }

    public static SplitPlan? ChoosePcmSplit(
        TimingCue cue,
        IReadOnlyList<PcmEnergyAnalyzer.ValleySample> samples,
        double windowSec = ValleyWindowSec,
        double minDepth = MinValleyDepth)
    {
        var text = cue.Text ?? "";
        var cuts = ListLegalCuts(text);
        if (cuts.Count == 0) return null;
        if (!(cue.End > cue.Start)) return null;

        SplitPlan? best = null;
        foreach (var cut in cuts)
        {
            var prior = CutPriorSec(cue, cut.Index, text.Length);
            PcmEnergyAnalyzer.ValleySample? deepest = null;
            foreach (var sample in samples)
            {
                var sec = sample.Ms / 1000.0;
                if (Math.Abs(sec - prior) > windowSec) continue;
                if (deepest is null || sample.Depth > deepest.Value.Depth)
                    deepest = sample;
            }
            if (deepest is null || deepest.Value.Depth < minDepth) continue;
            var mid = ClampSplitSec(cue.Start, cue.End, deepest.Value.Ms / 1000.0);
            if (mid is null) continue;
            if (best is null || deepest.Value.Depth > best.Value.Depth)
            {
                best = new SplitPlan(cut.Index, mid.Value, deepest.Value.Depth);
            }
        }
        return best;
    }

    /// <summary>Apply one split; returns null if orphan / invalid.</summary>
    public static (TimingCue Left, TimingCue Right)? ApplySplit(TimingCue cue, SplitPlan plan)
    {
        var text = cue.Text ?? "";
        if (plan.CutIndex <= 0 || plan.CutIndex >= text.Length) return null;
        var leftText = text[..plan.CutIndex].Trim();
        var rightText = text[plan.CutIndex..].Trim();
        if (IsOrphanFragment(leftText) || IsOrphanFragment(rightText)) return null;
        var mid = plan.MidSec;
        if (ClampSplitSec(cue.Start, cue.End, mid) is null) return null;

        return (
            new TimingCue { Start = cue.Start, End = mid, Text = leftText },
            new TimingCue { Start = mid, End = cue.End, Text = rightText });
    }

    /// <summary>Split selected long cues; returns expanded list.</summary>
    public static List<TimingCue> ApplySplits(
        IReadOnlyList<TimingCue> cues,
        ReadOnlySpan<short> pcm,
        double windowStartSec,
        bool soft,
        int maxSplits,
        out int splitCount)
    {
        splitCount = 0;
        var candidates = new HashSet<int>(SelectCandidateIndexes(cues, soft, maxSplits));
        if (candidates.Count == 0)
            return cues.Select(Clone).ToList();

        var result = new List<TimingCue>(cues.Count + candidates.Count);
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            if (!candidates.Contains(i))
            {
                result.Add(Clone(cue));
                continue;
            }

            var samples = PcmEnergyAnalyzer.SampleValleysAlongCue(
                pcm, cue.Start, cue.End, windowStartSec);
            var plan = ChoosePcmSplit(cue, samples);
            if (plan is null)
            {
                result.Add(Clone(cue));
                continue;
            }

            var parts = ApplySplit(cue, plan.Value);
            if (parts is null)
            {
                result.Add(Clone(cue));
                continue;
            }

            result.Add(parts.Value.Left);
            result.Add(parts.Value.Right);
            splitCount++;
        }

        return result;
    }

    private static TimingCue Clone(TimingCue c) => new()
    {
        Start = c.Start,
        End = c.End,
        Text = c.Text,
        Words = c.Words is null ? null : new List<WordStamp>(c.Words),
    };
}
