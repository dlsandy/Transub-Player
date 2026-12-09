using System.Text.RegularExpressions;

namespace TransubPlayer.Services;

/// <summary>Content class for picture-enhance tuning (not a user-facing mode).</summary>
public enum VideoEnhanceContentKind
{
    General = 0,
    /// <summary>Line art / anime — lighter deband, slightly stronger edge CAS.</summary>
    Anime = 1,
    /// <summary>Soft / low-bitrate rip — stronger deband, milder sharpen.</summary>
    SoftWeb = 2,
}

/// <summary>Filename + scene heuristics for <see cref="VideoEnhanceContentKind"/>.</summary>
internal static class VideoEnhanceContent
{
    private static readonly Regex SoftRip = new(
        @"\b(240p|360p|480p|cam|hdcam|telesync|webrip|hdtv|xvid|divx)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static VideoEnhanceContentKind Resolve(string? mediaPath, SceneProfile? scene)
    {
        if (scene is not null
            && string.Equals(scene.ContentProfile, "anime", StringComparison.OrdinalIgnoreCase))
            return VideoEnhanceContentKind.Anime;

        if (string.IsNullOrWhiteSpace(mediaPath))
            return VideoEnhanceContentKind.General;

        string hay;
        try
        {
            var file = Path.GetFileNameWithoutExtension(mediaPath) ?? "";
            var dir = Path.GetFileName(Path.GetDirectoryName(mediaPath) ?? "") ?? "";
            hay = file + " " + dir;
        }
        catch
        {
            return VideoEnhanceContentKind.General;
        }

        if (LooksAnime(hay))
            return VideoEnhanceContentKind.Anime;
        if (SoftRip.IsMatch(hay))
            return VideoEnhanceContentKind.SoftWeb;
        return VideoEnhanceContentKind.General;
    }

    private static readonly string[] AnimeKeysCjk =
        ["アニメ", "番剧", "番劇", "剧场版", "劇場版"];

    private static readonly Regex AnimeKeysLatin = new(
        @"\b(anime|ova|oad)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static bool LooksAnime(string hay)
    {
        if (AnimeKeysLatin.IsMatch(hay))
            return true;
        foreach (var k in AnimeKeysCjk)
        {
            if (hay.Contains(k, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
