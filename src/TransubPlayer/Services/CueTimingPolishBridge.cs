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
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            return;
        if (!WavPcm.TryReadFile(wavPath, out var pcm, out var sampleRate))
        {
            log?.Invoke("timing polish: wav read failed");
            return;
        }

        var slice = new List<TimingCue>(cues.Count - fromIndex);
        for (var i = fromIndex; i < cues.Count; i++)
        {
            var c = cues[i];
            slice.Add(new TimingCue
            {
                Start = c.Start,
                End = c.End,
                Text = c.Text ?? "",
            });
        }

        var options = new TimingPolishOptions
        {
            Mode = TimingPolishOptions.NormalizeMode(asrTimingPolishMode),
            SoftProfile = TimingPolishOptions.IsSoftContentProfile(contentProfile),
            WindowStartSec = windowStartSec,
            WindowEndSec = windowStartSec + Math.Max(0.35, windowLenSec),
            SampleRate = sampleRate > 0 ? sampleRate : PcmEnergyAnalyzer.DefaultSampleRate,
        };

        var result = CueTimingPolish.PolishWindow(slice, pcm, options);
        if (!result.Applied && !result.RolledBack)
            return;

        cues.RemoveRange(fromIndex, cues.Count - fromIndex);
        var idx = fromIndex;
        foreach (var t in result.Cues)
        {
            cues.Add(new Cue
            {
                Index = ++idx,
                Start = t.Start,
                End = Math.Max(t.End, t.Start + 0.05),
                Text = t.Text,
            });
        }

        // Reindex full list so SRT indices stay contiguous.
        for (var i = 0; i < cues.Count; i++)
            cues[i].Index = i + 1;

        log?.Invoke(
            result.RolledBack
                ? $"timing polish rollback · {result.Summary}"
                : $"timing polish · {result.Summary}");
    }
}
