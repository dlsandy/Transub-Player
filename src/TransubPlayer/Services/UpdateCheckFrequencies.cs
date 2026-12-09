namespace TransubPlayer.Services;

/// <summary>How often startup update checks may run when <see cref="AppSettings.CheckUpdatesOnStartup"/> is on.</summary>
internal static class UpdateCheckFrequencies
{
    public const string Daily = "daily";
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";

    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Weekly;
        return raw.Trim().ToLowerInvariant() switch
        {
            Daily or "day" or "1d" => Daily,
            Weekly or "week" or "7d" => Weekly,
            Monthly or "month" or "30d" => Monthly,
            _ => Weekly,
        };
    }

    public static TimeSpan Interval(string? raw)
        => Normalize(raw) switch
        {
            Daily => TimeSpan.FromDays(1),
            Monthly => TimeSpan.FromDays(30),
            _ => TimeSpan.FromDays(7),
        };
}
