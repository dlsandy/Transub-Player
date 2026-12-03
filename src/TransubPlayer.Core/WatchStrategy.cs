namespace TransubPlayer.Core;

/// <summary>User-facing watch presets that collapse open-path bool jungles.</summary>
public enum WatchStrategy
{
    /// <summary>Play immediately; auto re-ASR when lagging; show source while MT catches up.</summary>
    WatchAlong = 0,
    /// <summary>Pause until first translated coverage (or WaitForZhMinutes).</summary>
    WaitForTranslation = 1,
}

public static class WatchStrategies
{
    public const string WatchAlong = "watch_along";
    public const string WaitForTranslation = "wait_translation";

    public static string ToSetting(WatchStrategy s) => s switch
    {
        WatchStrategy.WaitForTranslation => WaitForTranslation,
        _ => WatchAlong,
    };

    public static WatchStrategy Parse(string? raw)
    {
        if (string.Equals(raw, WaitForTranslation, StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "wait", StringComparison.OrdinalIgnoreCase))
            return WatchStrategy.WaitForTranslation;
        return WatchStrategy.WatchAlong;
    }

    public static void Apply(WatchStrategy strategy, out bool playImmediately, out bool waitForZh, out bool autoRestart)
    {
        switch (strategy)
        {
            case WatchStrategy.WaitForTranslation:
                playImmediately = false;
                waitForZh = true;
                autoRestart = true;
                break;
            default:
                playImmediately = true;
                waitForZh = false;
                autoRestart = true;
                break;
        }
    }

    public static WatchStrategy FromLegacy(bool playImmediately, bool waitForZh)
    {
        if (!playImmediately && waitForZh)
            return WatchStrategy.WaitForTranslation;
        return WatchStrategy.WatchAlong;
    }
}
