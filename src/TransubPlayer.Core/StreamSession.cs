namespace TransubPlayer.Core;

/// <summary>Whether a media URL/path should use VOD chunked ASR or live rolling ASR.</summary>
public enum StreamAsrMode
{
    None,
    VodPreview,
    LiveRolling,
}

public static class StreamSession
{
    /// <summary>
    /// Live rolling when non-local and duration unknown/tiny (or forced).
    /// Network VOD with known duration uses normal preview windows.
    /// </summary>
    public static StreamAsrMode ResolveAsrMode(bool isNonLocal, bool isScreenCapture, double durationSeconds, bool liveAsrEnabled)
    {
        if (!isNonLocal && !isScreenCapture)
            return StreamAsrMode.VodPreview;

        var openEnded = isScreenCapture || durationSeconds <= 1;
        if (openEnded)
            return liveAsrEnabled ? StreamAsrMode.LiveRolling : StreamAsrMode.None;

        return StreamAsrMode.VodPreview;
    }
}
