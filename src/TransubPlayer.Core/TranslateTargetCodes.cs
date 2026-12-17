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
    public const string PtBr = "pt-BR";
    public const string Ja = "ja";
    public const string Ko = "ko";
    public const string Ru = "ru";

    public static readonly string[] All = [Zh, ZhHant, En, Es, PtBr, Ja, Ko, Ru];

    public static string Normalize(string? raw)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0) return Zh;
        var lower = t.ToLowerInvariant().Replace('_', '-');
        return lower switch
        {
            En or "eng" or "english" => En,
            Es or "spa" or "esp" or "spanish" or "español" or "espanol" => Es,
            PtBr or "pt" or "pt-br" or "pt-pt" or "portuguese" or "português" or "portugues"
                or "brazilian" or "brazil" => PtBr,
            Ja or "jp" or "japanese" => Ja,
            Ko or "kr" or "korean" => Ko,
            Ru or "rus" or "russian" => Ru,
            "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" or "zht" or "hant"
                or "traditional" or "traditional-chinese" => ZhHant,
            Zh or "cn" or "zh-cn" or "zh-hans" or "chinese" or "simplified"
                or "simplified-chinese" => Zh,
            _ => Zh,
        };
    }

    /// <summary>Sidecar / cache filename segment (safe on Windows &amp; macOS).</summary>
    public static string FileSuffix(string? target) => Normalize(target) switch
    {
        ZhHant => "zh-Hant",
        En => En,
        Es => Es,
        PtBr => PtBr,
        Ja => Ja,
        Ko => Ko,
        Ru => Ru,
        _ => Zh,
    };
}
