using TransubPlayer.Core;

namespace TransubPlayer.Services;

/// <summary>Maps Player stream state onto <see cref="StreamAsrMode"/> (VOD vs live rolling).</summary>
internal static class StreamSessionController
{
    public static StreamAsrMode Resolve(
        string? mediaPath,
        double durationSeconds,
        bool liveAsrEnabled)
    {
        if (string.IsNullOrWhiteSpace(mediaPath))
            return StreamAsrMode.None;

        var nonLocal = MediaSourceHelper.IsNonLocalMedia(mediaPath);
        var screen = MediaSourceHelper.IsScreenCapture(mediaPath);
        return StreamSession.ResolveAsrMode(nonLocal, screen, durationSeconds, liveAsrEnabled);
    }
}
