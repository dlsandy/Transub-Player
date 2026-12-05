using TransubPlayer.Core.Subtitles;

namespace TransubPlayer.Core.Timing;

/// <summary>
/// Shared post-ASR timing polish for one extract WAV window (Win + Engine).
/// </summary>
public static class WavWindowTimingPolish
{
    public static CueTimingPolish.Result? TryPolishFile(
        IReadOnlyList<TimingCue> windowCues,
        string? wavPath,
        TimingPolishOptions options,
        Action<string>? log = null)
    {
        if (!TimingPolishOptions.ShouldRun(options.Mode))
            return null;
        if (windowCues.Count == 0)
            return null;
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            return null;
        if (!WavPcm.TryReadFile(wavPath, out var pcm, out var sampleRate))
        {
            log?.Invoke("timing polish: wav read failed · " + WavPcm.DescribeReadFailure(wavPath));
            return null;
        }

        var opts = new TimingPolishOptions
        {
            Mode = options.Mode,
            SoftProfile = options.SoftProfile,
            MaxStartSnaps = options.MaxStartSnaps,
            MaxSentenceSplits = options.MaxSentenceSplits,
            WindowStartSec = options.WindowStartSec,
            WindowEndSec = options.WindowEndSec,
            SampleRate = sampleRate > 0 ? sampleRate : PcmEnergyAnalyzer.DefaultSampleRate,
        };

        return CueTimingPolish.PolishWindow(windowCues, pcm, opts);
    }

    /// <summary>Polish a trailing window of <see cref="SubtitleCue"/> in place (Engine path).</summary>
    public static void TryPolishSubtitleCues(
        List<SubtitleCue> cues,
        int fromIndex,
        string? wavPath,
        double windowStartSec,
        double windowLenSec,
        string? mode = "auto",
        string? contentProfile = null,
        Action<string>? log = null)
    {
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
            });
        }

        var options = new TimingPolishOptions
        {
            Mode = TimingPolishOptions.NormalizeMode(mode),
            SoftProfile = TimingPolishOptions.IsSoftContentProfile(contentProfile),
            WindowStartSec = windowStartSec,
            WindowEndSec = windowStartSec + Math.Max(0.35, windowLenSec),
        };

        var result = TryPolishFile(slice, wavPath, options, log);
        if (result is null || (!result.Applied && !result.RolledBack))
            return;

        cues.RemoveRange(fromIndex, cues.Count - fromIndex);
        var idx = fromIndex;
        foreach (var t in result.Cues)
        {
            cues.Add(new SubtitleCue
            {
                Index = ++idx,
                Start = t.Start,
                End = Math.Max(t.End, t.Start + 0.05),
                Text = t.Text,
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
