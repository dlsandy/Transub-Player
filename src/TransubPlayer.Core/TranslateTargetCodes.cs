namespace TransubPlayer.Core;

/// <summary>
/// Shared MT target language codes / preview filename suffixes.
/// UI labels stay in platform shells; path layout must use these codes only.
/// </summary>
public static class TranslateTargetCodes
{
    public const string Zh = "zh";
    public const string ZhHant = "zh-Hant";
    public const string En = "en";
    public const string Es = "es";
    public const string Ja = "ja";
    public const string Ko = "ko";

    public static readonly string[] All = [Zh, ZhHant, En, Es, Ja, Ko];

    public static string Normalize(string? raw)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0) return Zh;
        var lower = t.ToLowerInvariant();
        return lower switch
        {
            En or "eng" or "english" => En,
            Es or "spa" or "esp" or "spanish" or "español" or "espanol" => Es,
            Ja or "jp" or "japanese" => Ja,
            Ko or "kr" or "korean" => Ko,
            "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" or "zht" or "hant"
                or "traditional" or "traditional-chinese" or "zh_hant" or "zh_tw" => ZhHant,
            Zh or "cn" or "zh-cn" or "zh-hans" or "zh_hans" or "zh_cn"
                or "chinese" or "simplified" or "simplified-chinese" => Zh,
            _ => Zh,
        };
    }

    /// <summary>Sidecar / cache filename segment (safe on Windows &amp; macOS).</summary>
    public static string FileSuffix(string? target) => Normalize(target) switch
    {
        ZhHant => "zh-Hant",
        En => En,
        Es => Es,
        Ja => Ja,
        Ko => Ko,
        _ => Zh,
    };
}
