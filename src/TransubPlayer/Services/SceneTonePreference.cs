namespace TransubPlayer.Services;

/// <summary>User taste for one-shot scene tone grading on open.</summary>
public enum SceneTonePreference
{
    Natural = 0,
    Vivid = 1,
    Cinematic = 2,
    Film = 3,
    Atmosphere = 4,
    /// <summary>Dark / yellow / soft 90s-era PC &amp; anime material.</summary>
    EraRefresh = 5,
    /// <summary>Lift dark encodes / underexposed streams.</summary>
    Bright = 6,
    /// <summary>Warm skin / sunset cast.</summary>
    Warm = 7,
    /// <summary>Cool teal / night cast.</summary>
    Cool = 8,
    /// <summary>Punchy colors for animation / 番剧.</summary>
    Anime = 9,
}

internal static class SceneToneModes
{
    public const string Natural = "natural";
    public const string Vivid = "vivid";
    public const string Cinematic = "cinematic";
    public const string Film = "film";
    public const string Atmosphere = "atmosphere";
    public const string EraRefresh = "era_refresh";
    public const string Bright = "bright";
    public const string Warm = "warm";
    public const string Cool = "cool";
    public const string Anime = "anime";

    public static readonly SceneTonePreference[] All =
    [
        SceneTonePreference.Natural,
        SceneTonePreference.Bright,
        SceneTonePreference.Vivid,
        SceneTonePreference.Anime,
        SceneTonePreference.Warm,
        SceneTonePreference.Cool,
        SceneTonePreference.Cinematic,
        SceneTonePreference.Film,
        SceneTonePreference.Atmosphere,
        SceneTonePreference.EraRefresh,
    ];

    public static SceneTonePreference Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return SceneTonePreference.Natural;

        return raw.Trim().ToLowerInvariant() switch
        {
            Vivid or "vibrant" => SceneTonePreference.Vivid,
            Cinematic or "cinema" or "movie" => SceneTonePreference.Cinematic,
            Film or "vintage" => SceneTonePreference.Film,
            Atmosphere or "mood" or "fog" or "aesthetic" => SceneTonePreference.Atmosphere,
            EraRefresh or "era-refresh" or "restore" or "retro_clear" or "旧作焕新" => SceneTonePreference.EraRefresh,
            Bright or "lift" or "brighten" or "提亮" => SceneTonePreference.Bright,
            Warm or "warmth" or "暖调" => SceneTonePreference.Warm,
            Cool or "cold" or "teal" or "冷调" => SceneTonePreference.Cool,
            Anime or "cartoon" or "番剧" or "动画" => SceneTonePreference.Anime,
            _ => SceneTonePreference.Natural,
        };
    }

    public static string ToSetting(SceneTonePreference preference) => preference switch
    {
        SceneTonePreference.Vivid => Vivid,
        SceneTonePreference.Cinematic => Cinematic,
        SceneTonePreference.Film => Film,
        SceneTonePreference.Atmosphere => Atmosphere,
        SceneTonePreference.EraRefresh => EraRefresh,
        SceneTonePreference.Bright => Bright,
        SceneTonePreference.Warm => Warm,
        SceneTonePreference.Cool => Cool,
        SceneTonePreference.Anime => Anime,
        _ => Natural,
    };

    public static string LabelKey(SceneTonePreference preference) => preference switch
    {
        SceneTonePreference.Vivid => "ColorGrade.SceneTone.Pref.Vivid",
        SceneTonePreference.Cinematic => "ColorGrade.SceneTone.Pref.Cinematic",
        SceneTonePreference.Film => "ColorGrade.SceneTone.Pref.Film",
        SceneTonePreference.Atmosphere => "ColorGrade.SceneTone.Pref.Atmosphere",
        SceneTonePreference.EraRefresh => "ColorGrade.SceneTone.Pref.EraRefresh",
        SceneTonePreference.Bright => "ColorGrade.SceneTone.Pref.Bright",
        SceneTonePreference.Warm => "ColorGrade.SceneTone.Pref.Warm",
        SceneTonePreference.Cool => "ColorGrade.SceneTone.Pref.Cool",
        SceneTonePreference.Anime => "ColorGrade.SceneTone.Pref.Anime",
        _ => "ColorGrade.SceneTone.Pref.Natural",
    };
}
