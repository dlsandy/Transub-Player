namespace TransubPlayer.Core.Timing;

/// <summary>
/// Float-safe clamp for media times. <see cref="Math.Clamp"/> throws when min &gt; max
/// (common when adding a minimum duration to a stamp already at the segment end).
/// </summary>
public static class TimeClamp
{
    public static double Sec(double value, double min, double max)
    {
        if (double.IsNaN(value)) return min;
        if (max < min)
            (min, max) = (max, min);
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    /// <summary>
    /// Clamp <paramref name="end"/> into [start+minDur, hi] without throwing when the
    /// segment is shorter than <paramref name="minDur"/>.
    /// </summary>
    public static double EndSec(double end, double start, double hi, double minDur = 0.05)
    {
        if (hi < start)
            (start, hi) = (hi, start);
        var floor = Math.Min(start + Math.Max(0, minDur), hi);
        return Sec(end, floor, hi);
    }
}
