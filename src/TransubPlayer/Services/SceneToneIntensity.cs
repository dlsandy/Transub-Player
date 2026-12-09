namespace TransubPlayer.Services;

public enum SceneToneIntensity
{
    Weak = 0,
    Medium = 1,
    Strong = 2,
}

internal static class SceneToneIntensities
{
    public const string Weak = "weak";
    public const string Medium = "medium";
    public const string Strong = "strong";

    public static readonly SceneToneIntensity[] All =
    [
        SceneToneIntensity.Weak,
        SceneToneIntensity.Medium,
        SceneToneIntensity.Strong,
    ];

    public static SceneToneIntensity Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return SceneToneIntensity.Medium;
        return raw.Trim().ToLowerInvariant() switch
        {
            Weak or "low" or "mild" or "light" => SceneToneIntensity.Weak,
            Strong or "high" => SceneToneIntensity.Strong,
            _ => SceneToneIntensity.Medium,
        };
    }

    public static string ToSetting(SceneToneIntensity intensity) => intensity switch
    {
        SceneToneIntensity.Weak => Weak,
        SceneToneIntensity.Strong => Strong,
        _ => Medium,
    };

    public static string LabelKey(SceneToneIntensity intensity) => intensity switch
    {
        SceneToneIntensity.Weak => "ColorGrade.SceneTone.Intensity.Weak",
        SceneToneIntensity.Strong => "ColorGrade.SceneTone.Intensity.Strong",
        _ => "ColorGrade.SceneTone.Intensity.Medium",
    };

    /// <summary>Scale factor applied to non-zero grade knobs after mapping.</summary>
    public static double Factor(SceneToneIntensity intensity) => intensity switch
    {
        SceneToneIntensity.Weak => 0.62,
        SceneToneIntensity.Strong => 1.28,
        _ => 1.0,
    };
}

public enum SceneToneUiPhase
{
    Off = 0,
    Analyzing = 1,
    Active = 2,
    Following = 3,
    Paused = 4,
    BaselineOnly = 5,
}

public readonly record struct SceneToneUiState(
    SceneToneUiPhase Phase,
    string? SceneTag,
    SceneTonePreference Preference,
    SceneToneIntensity Intensity,
    bool FollowEnabled,
    bool FollowPaused);
