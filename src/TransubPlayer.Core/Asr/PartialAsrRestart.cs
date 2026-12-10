namespace TransubPlayer.Core.Asr;

/// <summary>
/// Partial ASR restart keeps seed cues up to the playhead and re-decodes from an earlier
/// chunk. These checks stop that overlap from being demuxed twice or written twice.
/// </summary>
public static class PartialAsrRestart
{
    /// <summary>
    /// True when the whole window ends inside the seed, so extract + Whisper can be skipped.
    /// The window that crosses <paramref name="seedCoveredThrough"/> is not skipped.
    /// </summary>
    public static bool WindowAlreadyCovered(
        double windowStart,
        double windowLength,
        double seedCoveredThrough,
        double startFromSeconds)
    {
        if (startFromSeconds <= 0.5 || seedCoveredThrough <= 0.5)
            return false;
        return windowStart + windowLength <= seedCoveredThrough + 0.15;
    }

    /// <summary>
    /// Drop a newly recognized cue that ends inside the seed. Cues that run past the
    /// playhead are kept so the crossing sentence is not lost.
    /// </summary>
    public static bool KeepRecognizedCue(
        double cueEnd,
        double seedCoveredThrough,
        double startFromSeconds)
    {
        if (startFromSeconds <= 0.5 || seedCoveredThrough <= 0.5)
            return true;
        return cueEnd > seedCoveredThrough + 0.05;
    }
}
