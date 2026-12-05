using System.Globalization;

namespace TransubPlayer.Core.Subtitles;

/// <summary>Invariant SRT timestamp formatting (HH:MM:SS,mmm).</summary>
public static class SrtTimestamp
{
    public static string Format(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var ts = TimeSpan.FromSeconds(seconds);
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00},{3:000}",
            (int)ts.TotalHours,
            ts.Minutes,
            ts.Seconds,
            ts.Milliseconds);
    }
}
