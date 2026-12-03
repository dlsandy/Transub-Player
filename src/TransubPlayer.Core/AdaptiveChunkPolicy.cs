namespace TransubPlayer.Core;

/// <summary>VOD ASR window lengths: short first window, longer steady state, overlap for continuity.</summary>
public static class AdaptiveChunkPolicy
{
    public const double FirstChunkSec = 30;
    public const double SteadyChunkSec = 90;
    public const double OverlapSec = 2;
    public const double SpeculativeAheadSec = 180;

    public static double ChunkStepSec => SteadyChunkSec - OverlapSec;

    public static double WindowForIndex(int windowIndex)
        => windowIndex <= 0 ? FirstChunkSec : SteadyChunkSec;

    /// <summary>Align playhead restart to a previous chunk boundary so overlap re-covers seams.</summary>
    public static double AlignRestartStart(double playheadSeconds)
    {
        var step = ChunkStepSec;
        if (playheadSeconds <= step)
            return 0;
        var chunk = (int)Math.Floor(playheadSeconds / step);
        return Math.Max(0, (chunk - 1) * step);
    }

    /// <summary>Next speculative window start when idle ahead of playhead (capped).</summary>
    public static double NextSpeculativeStart(double coveredThrough, double playhead, double mediaDuration)
    {
        if (mediaDuration <= 1)
            return coveredThrough;
        var target = Math.Min(mediaDuration, playhead + SpeculativeAheadSec);
        if (coveredThrough >= target - 0.5)
            return coveredThrough;
        return coveredThrough;
    }
}
