namespace TransubPlayer.Core;

/// <summary>
/// Open-path "wait for translation" release target: still waits for ZH (product),
/// but does not require a full minute of coverage before the first play.
/// </summary>
public static class WaitZhRelease
{
    /// <summary>
    /// Cap for first-play release when the user asked for a long buffer (minutes &gt; 0).
    /// Aligns with one short ASR window so the first Chinese lines can start playback.
    /// </summary>
    public static double FirstPlayCapSec => AdaptiveChunkPolicy.FirstChunkSec + 3;

    /// <summary>
    /// Seconds of translated frontier required before unpausing.
    /// <paramref name="configuredMinutes"/> ≤ 0 → first ZH cue (~0.05s).
    /// Otherwise min(minutes×60, <see cref="FirstPlayCapSec"/>) for open-path snappiness.
    /// </summary>
    public static double TargetSeconds(double configuredMinutes, double playheadSeconds = 0)
    {
        var minutes = Math.Clamp(configuredMinutes, 0, 30);
        double target;
        if (minutes <= 0)
            target = 0.05;
        else
            target = Math.Min(minutes * 60.0, FirstPlayCapSec);

        // Mid-file resume: need coverage at the playhead, not only from t=0.
        if (playheadSeconds > 1.5)
            return Math.Max(target, playheadSeconds);
        return target;
    }
}
