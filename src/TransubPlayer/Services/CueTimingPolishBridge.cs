using TransubPlayer.Core.Timing;

namespace TransubPlayer.Services;

/// <summary>
/// Maps Player <see cref="Cue"/> ↔ Core timing polish for one ASR extract window.
/// </summary>
internal static class CueTimingPolishBridge
{
    public static void TryPolishWindowCues(
        List<Cue> cues,
        int fromIndex,
        string? wavPath,
        double windowStartSec,
        double windowLenSec,
        string? asrTimingPolishMode,
        string? contentProfile,
        Action<string>? log = null)
    {
        if (!TimingPolishOptions.ShouldRun(asrTimingPolishMode))
            return;
        if (fromIndex < 0 || fromIndex >= cues.Count)
            return;

        var slice = new List<TimingCue>(cues.Count - fromIndex);
        for (var i = fromIndex; i < cues.Count; i++)
        {
            var c = cues[i];
            slice.Add(new TimingCue
            {
                Start = c.Start,
                End = c.End,
                Text = c.Text ?? "",
                Words = c.Words is null ? null : new List<WordStamp>(c.Words),
            });
        }

        var options = new TimingPolishOptions
        {
            Mode = TimingPolishOptions.NormalizeMode(asrTimingPolishMode),
            SoftProfile = TimingPolishOptions.IsSoftContentProfile(contentProfile),
            WindowStartSec = windowStartSec,
            WindowEndSec = windowStartSec + Math.Max(0.35, windowLenSec),
        };

        var result = WavWindowTimingPolish.TryPolishFile(slice, wavPath, options, log);
        if (result is null || (!result.Applied && !result.RolledBack))
            return;

        // Preserve Zh on cues that survive polish by start-time match when possible.
        var zhByStart = new Dictionary<double, string?>();
        for (var i = fromIndex; i < cues.Count; i++)
            zhByStart[cues[i].Start] = cues[i].Zh;

        cues.RemoveRange(fromIndex, cues.Count - fromIndex);
        var idx = fromIndex;
        foreach (var t in result.Cues)
        {
            zhByStart.TryGetValue(t.Start, out var zh);
            cues.Add(new Cue
            {
                Index = ++idx,
                Start = t.Start,
                End = Math.Max(t.End, t.Start + 0.05),
                Text = t.Text,
                Zh = zh,
            });
        }

        for (var i = 0; i < cues.Count; i++)
            cues[i].Index = i + 1;

        log?.Invoke(
            result.RolledBack
                ? $"timing polish rollback · {result.Summary}"
                : $"timing polish · {result.Summary}");
    }
}
