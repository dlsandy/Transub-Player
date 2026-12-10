namespace TransubPlayer.Core.Asr;

/// <summary>When to push partial ASR cues to the screen during one window.</summary>
public static class AsrIncrementalFlush
{
    /// <summary>After the first cue of a window, coalesce further flushes to this interval.</summary>
    public const double CoalesceSec = 0.75;

    public static bool ShouldFlush(bool flushedThisWindow, double secondsSinceLastFlush)
        => !flushedThisWindow || secondsSinceLastFlush >= CoalesceSec;
}
