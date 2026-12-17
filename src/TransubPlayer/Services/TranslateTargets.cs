using TransubPlayer.Core;
using TransubPlayer.Localization;

namespace TransubPlayer.Services;

/// <summary>
/// Preview MT output language (UI helpers). Codes / filename suffixes live in
/// <see cref="TranslateTargetCodes"/> — keep those as the single source of truth.
/// </summary>
internal static class TranslateTargets
{
    public const string Zh = TranslateTargetCodes.Zh;
    /// <summary>Traditional Chinese (written form). Distinct from <see cref="Zh"/> (Simplified).</summary>
    public const string ZhHant = TranslateTargetCodes.ZhHant;
    public const string En = TranslateTargetCodes.En;
    public const string Es = TranslateTargetCodes.Es;
    public const string PtBr = TranslateTargetCodes.PtBr;
    public const string Ja = TranslateTargetCodes.Ja;
    public const string Ko = TranslateTargetCodes.Ko;
    public const string Ru = TranslateTargetCodes.Ru;

    public static readonly string[] All = TranslateTargetCodes.All;

    public static string Normalize(string? raw) => TranslateTargetCodes.Normalize(raw);

    public static bool IsEnglish(string? target) => Normalize(target) == En;
    public static bool IsSpanish(string? target) => Normalize(target) == Es;
    public static bool IsPortuguese(string? target) => Normalize(target) == PtBr;
    public static bool IsRussian(string? target) => Normalize(target) == Ru;
    public static bool IsChinese(string? target)
    {
        var t = Normalize(target);
        return t is Zh or ZhHant;
    }

    public static bool IsSimplifiedChinese(string? target) => Normalize(target) == Zh;
    public static bool IsTraditionalChinese(string? target) => Normalize(target) == ZhHant;
    public static bool IsJapanese(string? target) => Normalize(target) == Ja;
    public static bool IsKorean(string? target) => Normalize(target) == Ko;

    public static bool IsEnglish(AppSettings settings) => IsEnglish(settings.TranslateTarget);
    public static bool IsSpanish(AppSettings settings) => IsSpanish(settings.TranslateTarget);
    public static bool IsPortuguese(AppSettings settings) => IsPortuguese(settings.TranslateTarget);
    public static bool IsRussian(AppSettings settings) => IsRussian(settings.TranslateTarget);
    public static bool IsChinese(AppSettings settings) => IsChinese(settings.TranslateTarget);
    public static bool IsSimplifiedChinese(AppSettings settings) => IsSimplifiedChinese(settings.TranslateTarget);
    public static bool IsTraditionalChinese(AppSettings settings) => IsTraditionalChinese(settings.TranslateTarget);
    public static bool IsJapanese(AppSettings settings) => IsJapanese(settings.TranslateTarget);
    public static bool IsKorean(AppSettings settings) => IsKorean(settings.TranslateTarget);

    /// <summary>Sidecar / cache filename segment — delegates to Core.</summary>
    public static string FileSuffix(string? target) => TranslateTargetCodes.FileSuffix(target);

    public static string EnglishLabel(string? target) => Normalize(target) switch
    {
        En => "English",
        Es => "Spanish",
        PtBr => "Brazilian Portuguese",
        Ja => "Japanese",
        Ko => "Korean",
        Ru => "Russian",
        ZhHant => "Traditional Chinese",
        _ => "Simplified Chinese",
    };

    public static string ChineseLabel(string? target) => Normalize(target) switch
    {
        En => "英语",
        Es => "西班牙语",
        PtBr => "葡萄牙语（巴西）",
        Ja => "日语",
        Ko => "韩语",
        Ru => "俄语",
        ZhHant => "繁体中文",
        _ => "简体中文",
    };

    /// <summary>
    /// Default translation target from UI preference (<c>auto</c> / catalog tag).
    /// zh-Hans → zh; zh-Hant → zh-Hant; en → en; es → es; pt-BR → pt-BR;
    /// ja → ja; ko → ko; ru → ru; unknown → zh.
    /// </summary>
    public static string FromUiLanguage(string? uiLanguagePreference)
    {
        var tag = UiLanguages.Resolve(uiLanguagePreference);
        if (tag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            return En;
        if (tag.StartsWith("es", StringComparison.OrdinalIgnoreCase))
            return Es;
        if (tag.StartsWith("pt", StringComparison.OrdinalIgnoreCase))
            return PtBr;
        if (tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
            return Ja;
        if (tag.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
            return Ko;
        if (tag.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
            return Ru;
        if (tag.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase)
            || tag.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase)
            || tag.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase))
            return ZhHant;
        return Zh;
    }
}
