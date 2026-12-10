namespace TransubPlayer.Core.Asr;

/// <summary>
/// User seeks restart recognition from the playhead. Small gaps stay on the current job
/// so a scrub inside the next few seconds does not cancel Whisper.
/// </summary>
public static class PlayheadAsrRestart
{
    /// <summary>Keep the current job when the playhead is at most this far past the source frontier.</summary>
    public const double ContinueWithinSec = 8;

    public const double MinPlayheadSec = 15;

    public static bool ShouldRestart(double playheadSeconds, double sourceFrontierSeconds, bool restartAllowed)
    {
        if (!restartAllowed || playheadSeconds < MinPlayheadSec)
            return false;
        if (sourceFrontierSeconds <= 0.5)
            return true;
        return playheadSeconds > sourceFrontierSeconds + ContinueWithinSec;
    }
}
