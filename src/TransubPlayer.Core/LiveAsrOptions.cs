namespace TransubPlayer.Core.Engines;

/// <summary>Rolling-window live ASR knobs (true live / screen capture / open-ended HLS).</summary>
public sealed class LiveAsrOptions
{
    /// <summary>Seconds of audio per recognition slice.</summary>
    public double WindowSec { get; init; } = 12;

    /// <summary>Overlap between consecutive live windows.</summary>
    public double OverlapSec { get; init; } = 1.5;

    /// <summary>Hard cap on retained cues (bounded memory).</summary>
    public int MaxCues { get; init; } = 400;

    /// <summary>Drop cues older than this many seconds behind the live tip.</summary>
    public double RetainBehindSec { get; init; } = 600;

    public static LiveAsrOptions Default { get; } = new();
}
