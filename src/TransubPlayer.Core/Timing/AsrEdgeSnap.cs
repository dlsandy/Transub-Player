namespace TransubPlayer.Core.Timing;

/// <summary>
/// Cheap start/edge snap: long low-CPS cues tightened to PCM speech bounds (tighten-only).
/// Mirrors Transub3 <c>asr-start-snap-core</c> + <c>proposeEdgeSnap</c> force path.
/// </summary>
public static class AsrEdgeSnap
{
    public const double SoftMinDurSec = 2.8;
    public const double HardMinDurSec = 4.0;
    public const double LowCps = 3.6;
    public const double VeryLowCps = 2.2;

    public sealed class SnapResult
    {
        public int Index { get; init; }
        public double Start { get; init; }
        public double End { get; init; }
        public bool Changed { get; init; }
        public string Reason { get; init; } = "";
    }

    public sealed class SnapClampOptions
    {
        public bool SoftProfile { get; init; }
        public double HeadPadSec { get; init; }
        public double TailPadSec { get; init; }
        public double MinDurSec { get; init; }
        public double MinShiftSec { get; init; }
        public double MaxShiftSec { get; init; }
        public double SilenceThrFactor { get; init; }
        public bool StartOnly { get; init; }

        public static SnapClampOptions ForProfile(bool soft) => new()
        {
            SoftProfile = soft,
            HeadPadSec = soft ? 0.030 : 0.050,
            TailPadSec = soft ? 0.080 : 0.070,
            MinDurSec = soft ? 0.280 : 0.320,
            MinShiftSec = 0.060,
            MaxShiftSec = soft ? 2.800 : 1.400,
            SilenceThrFactor = soft ? 0.38 : 0.42,
        };

        /// <summary>
        /// Extremely sparse long cues (e.g. 30s for「おやすみなさい」) need a larger tighten
        /// budget than the default 1.4–2.8s, otherwise PCM polish barely moves the edges.
        /// </summary>
        public static SnapClampOptions ForCue(TimingCue cue, bool soft, bool startOnly = false)
        {
            var baseline = ForProfile(soft);
            return new SnapClampOptions
            {
                SoftProfile = baseline.SoftProfile,
                HeadPadSec = baseline.HeadPadSec,
                TailPadSec = baseline.TailPadSec,
                MinDurSec = baseline.MinDurSec,
                MinShiftSec = baseline.MinShiftSec,
                MaxShiftSec = ResolveMaxShiftSec(cue, soft),
                SilenceThrFactor = baseline.SilenceThrFactor,
                StartOnly = startOnly,
            };
        }
    }

    public static double ResolveMaxShiftSec(TimingCue cue, bool soft)
    {
        var baseline = soft ? 2.800 : 1.400;
        var dur = Math.Max(0, cue.End - cue.Start);
        if (dur < 8.0) return baseline;
        var cps = CueCps(cue);
        if (cps > VeryLowCps) return baseline;
        // Allow tightening most of the padded silence, but keep a hard ceiling.
        var expanded = Math.Max(baseline, dur * 0.75);
        return Math.Min(expanded, soft ? 16.0 : 12.0);
    }

    public static int TextCharLen(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var n = 0;
        foreach (var ch in text)
        {
            if (!char.IsWhiteSpace(ch))
                n++;
        }
        return n;
    }

    public static double CueCps(TimingCue cue)
    {
        var dur = Math.Max(0.05, cue.End - cue.Start);
        return TextCharLen(cue.Text) / dur;
    }

    public static bool IsSparseTimingCue(TimingCue cue, bool soft)
    {
        var dur = cue.End - cue.Start;
        var minDur = soft ? SoftMinDurSec : HardMinDurSec;
        if (dur < minDur) return false;
        var chars = TextCharLen(cue.Text);
        if (chars < 1) return false;
        var cps = chars / Math.Max(0.05, dur);
        if (cps <= VeryLowCps) return true;
        if (cps <= LowCps && chars <= 18) return true;
        if (soft && dur >= 5.0 && cps <= LowCps + 0.8) return true;
        return false;
    }

    public static double CandidateScore(TimingCue cue, bool soft)
    {
        var dur = cue.End - cue.Start;
        var cps = CueCps(cue);
        var score = Math.Min(40, dur / 0.2) + Math.Max(0, (LowCps - cps) * 12);
        if (soft) score += 8;
        if (IsPunctOrMoanHeavy(cue.Text)) score -= 6;
        return score;
    }

    public static bool IsPunctOrMoanHeavy(string? text)
    {
        var t = (text ?? "").Replace(" ", "").Replace("\t", "").Replace("\n", "");
        if (t.Length == 0) return true;
        var bare = StripPunct(t);
        if (bare.Length == 0) return true;
        return System.Text.RegularExpressions.Regex.IsMatch(
            bare,
            @"^(?:うん+|はい+|ええ+|えっ+|え+|あっ+|ああ+|はぁ+|はっ+|んっ+|んん+|ふぁ+|ふっ+|ひゃ+|ん+)+$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    public static IReadOnlyList<int> SelectCandidateIndexes(
        IReadOnlyList<TimingCue> cues,
        bool soft,
        int maxSnaps = 48)
    {
        var max = Math.Clamp(maxSnaps, 4, 80);
        var ranked = new List<(int Index, double Score, double Dur)>();
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            if (!IsSparseTimingCue(cue, soft)) continue;
            ranked.Add((i, CandidateScore(cue, soft), cue.End - cue.Start));
        }
        ranked.Sort(static (a, b) =>
        {
            var cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : b.Dur.CompareTo(a.Dur);
        });
        return ranked.Take(max).Select(r => r.Index).ToList();
    }

    public static SnapResult ProposeTighten(
        TimingCue cue,
        int index,
        ReadOnlySpan<short> pcm,
        double windowStartSec,
        double windowEndSec,
        SnapClampOptions opts,
        double? prevLimitSec = null,
        double? nextLimitSec = null)
    {
        var cueStart = cue.Start;
        var cueEnd = Math.Max(cueStart + 0.001, cue.End);
        var bounds = PcmEnergyAnalyzer.FindSpeechBoundsInCue(
            pcm,
            cueStart,
            cueEnd,
            windowStartSec,
            PcmEnergyAnalyzer.DefaultSampleRate,
            opts.SilenceThrFactor);
        if (bounds is null)
        {
            return new SnapResult
            {
                Index = index,
                Start = cueStart,
                End = cueEnd,
                Changed = false,
                Reason = "no_speech",
            };
        }

        var newStart = bounds.Value.SpeechStartSec - opts.HeadPadSec;
        var newEnd = opts.StartOnly ? cueEnd : bounds.Value.SpeechEndSec + opts.TailPadSec;

        newStart = Math.Max(windowStartSec, Math.Max(prevLimitSec ?? windowStartSec, newStart));
        newEnd = Math.Min(windowEndSec, Math.Min(nextLimitSec ?? windowEndSec, newEnd));

        if (Math.Abs(newStart - cueStart) > opts.MaxShiftSec)
            newStart = cueStart + Math.Sign(newStart - cueStart) * opts.MaxShiftSec;
        if (Math.Abs(newEnd - cueEnd) > opts.MaxShiftSec)
            newEnd = cueEnd + Math.Sign(newEnd - cueEnd) * opts.MaxShiftSec;

        return FilterSnapForAsr(
            new SnapResult
            {
                Index = index,
                Start = newStart,
                End = newEnd,
                Changed = true,
                Reason = "energy_bounds",
            },
            cueStart,
            cueEnd,
            opts);
    }

    /// <summary>Keep only tighten deltas: start later and/or end earlier; never expand.</summary>
    public static SnapResult FilterSnapForAsr(
        SnapResult snap,
        double cueStart,
        double cueEnd,
        SnapClampOptions opts)
    {
        if (!snap.Changed)
        {
            return new SnapResult
            {
                Index = snap.Index,
                Start = cueStart,
                End = cueEnd,
                Changed = false,
                Reason = snap.Reason,
            };
        }

        var newStart = snap.Start;
        var newEnd = snap.End;
        if (newStart < cueStart) newStart = cueStart;
        if (newEnd > cueEnd) newEnd = cueEnd;
        if (opts.StartOnly) newEnd = cueEnd;

        if (newStart - cueStart < opts.MinShiftSec) newStart = cueStart;
        if (cueEnd - newEnd < opts.MinShiftSec) newEnd = cueEnd;

        if (newEnd - newStart < opts.MinDurSec)
        {
            return new SnapResult
            {
                Index = snap.Index,
                Start = cueStart,
                End = cueEnd,
                Changed = false,
                Reason = "too_short",
            };
        }

        if (Math.Abs(newStart - cueStart) < 1e-6 && Math.Abs(newEnd - cueEnd) < 1e-6)
        {
            return new SnapResult
            {
                Index = snap.Index,
                Start = cueStart,
                End = cueEnd,
                Changed = false,
                Reason = "unchanged",
            };
        }

        if ((newEnd - newStart) > (cueEnd - cueStart) + 1e-6)
        {
            return new SnapResult
            {
                Index = snap.Index,
                Start = cueStart,
                End = cueEnd,
                Changed = false,
                Reason = "expand_rejected",
            };
        }

        return new SnapResult
        {
            Index = snap.Index,
            Start = newStart,
            End = newEnd,
            Changed = true,
            Reason = "energy_tighten",
        };
    }

    public static (List<TimingCue> Cues, int Changed) ApplySnaps(
        IReadOnlyList<TimingCue> cues,
        IEnumerable<SnapResult> snaps,
        double gapSec = 0.001)
    {
        var list = cues.Select(Clone).ToList();
        var byIdx = new Dictionary<int, SnapResult>();
        foreach (var s in snaps)
        {
            if (!s.Changed) continue;
            if (s.Index < 0 || s.Index >= list.Count) continue;
            byIdx[s.Index] = s;
        }

        var changed = 0;
        foreach (var (idx, snap) in byIdx)
        {
            var start = snap.Start;
            var end = snap.End;
            if (idx > 0)
                start = Math.Max(start, list[idx - 1].End + gapSec);
            if (idx < list.Count - 1)
                end = Math.Min(end, list[idx + 1].Start - gapSec);
            if (end - start < 0.12) continue;

            var before = list[idx];
            if (Math.Abs(before.Start - start) < 1e-4 && Math.Abs(before.End - end) < 1e-4)
                continue;

            list[idx] = new TimingCue
            {
                Start = start,
                End = end,
                Text = before.Text,
                Words = before.Words,
            };
            changed++;
        }

        return (list, changed);
    }

    private static TimingCue Clone(TimingCue c) => new()
    {
        Start = c.Start,
        End = c.End,
        Text = c.Text,
        Words = c.Words is null ? null : new List<WordStamp>(c.Words),
    };

    private static string StripPunct(string t)
        => System.Text.RegularExpressions.Regex.Replace(
            t,
            @"[。．！？\?!…、，,～~ー\-—「」『』（）()【】\[\]・.\u2026]+",
            "",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
