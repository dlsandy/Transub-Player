namespace TransubPlayer.Core;

/// <summary>
/// VOD ASR window lengths. With a playhead, short windows while catching up and long windows once ahead.
/// Without a playhead (batch / engine), the first window stays short and the rest stay long.
/// </summary>
public static class AdaptiveChunkPolicy
{
    /// <summary>First window when the host has no playhead.</summary>
    public const double FirstChunkSec = 12;
    /// <summary>
    /// Window while the cursor is still near the playhead (open, seek, catch-up).
    /// Kept ≥ cruise/3 so same-file demux + Vulkan Whisper do not fire every few seconds of playback.
    /// </summary>
    public const double CatchUpChunkSec = 24;
    /// <summary>Window once a little ahead of the playhead, before full steady state.</summary>
    public const double CruiseChunkSec = 30;
    public const double SteadyChunkSec = 90;
    public const double OverlapSec = 2;
    public const double SpeculativeAheadSec = 180;
    /// <summary>Cursor less than this far ahead of the playhead, and not far behind, uses <see cref="CatchUpChunkSec"/>.</summary>
    public const double CatchUpGapSec = 15;
    /// <summary>Cursor more than this far behind the playhead uses a longer window so startup is not paid every few seconds.</summary>
    public const double BehindGapSec = 12;
    /// <summary>
    /// Cursor at least this far ahead uses <see cref="SteadyChunkSec"/>.
    /// The buffer is a full steady window, so a slow extract does not run the playhead into a hole.
    /// </summary>
    public const double SteadyGapSec = 90;

    public static double ChunkStepSec => SteadyChunkSec - OverlapSec;

    public static double WindowForIndex(int windowIndex)
        => windowIndex <= 0 ? FirstChunkSec : SteadyChunkSec;

    /// <summary>
    /// Window length from how far <paramref name="cursorSeconds"/> is ahead of the playhead.
    /// A missing or non-finite playhead keeps <see cref="WindowForIndex"/>.
    /// </summary>
    public static double WindowForPlayhead(double cursorSeconds, double? playheadSeconds, int windowIndex)
    {
        if (playheadSeconds is not double playhead || !double.IsFinite(playhead))
            return WindowForIndex(windowIndex);

        var ahead = cursorSeconds - playhead;
        if (ahead >= SteadyGapSec)
            return SteadyChunkSec;
        // Far behind: a short window's libmpv startup costs more than it saves.
        // Right next to the playhead: keep the window short so the next line is not stuck behind a long extract.
        if (ahead >= CatchUpGapSec || ahead < -BehindGapSec)
            return CruiseChunkSec;
        return CatchUpChunkSec;
    }

    /// <summary>
    /// Restart just before the playhead so the first catch-up window covers the sentence
    /// being watched. Hosts must pass the raw playhead; this steps back <see cref="OverlapSec"/> once.
    /// </summary>
    public static double AlignRestartStart(double playheadSeconds)
    {
        if (playheadSeconds <= OverlapSec)
            return 0;
        return Math.Max(0, playheadSeconds - OverlapSec);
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
