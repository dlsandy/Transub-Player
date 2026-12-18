namespace TransubPlayer.Core.Mt;

/// <summary>
/// Shared numbered-line MT system prompts (Win TranslateClient script rules without sealed SoftSuffix).
/// </summary>
public static class NumberedMtSystemPrompt
{
    public static string ForRoute(string? sourceLang, string? targetLang, bool murasaki = false)
    {
        if (murasaki)
            return Murasaki(targetLang);
        return TranslateGemma(sourceLang, targetLang);
    }

    public static string TranslateGemma(string? sourceLang, string? targetLang)
    {
        var src = NormalizeSource(sourceLang);
        var tgt = TranslateTargetCodes.Normalize(targetLang);
        var srcCode = IsoSource(src);
        var tgtCode = IsoTarget(tgt);
        var tgtName = EnglishLabel(tgt);
        var scriptRule = tgt switch
        {
            TranslateTargetCodes.Ko =>
                " Target language is Korean. Write Hangul (한글) only — never Chinese characters, never Japanese.",
            TranslateTargetCodes.Es =>
                " Target language is Spanish. Write Spanish in Latin script only — never Chinese, Japanese, or Korean characters.",
            TranslateTargetCodes.Zh =>
                " Target language is Simplified Chinese (简体). Use simplified characters only — never Traditional Chinese.",
            TranslateTargetCodes.ZhHant =>
                " Target language is Traditional Chinese (繁體). Use traditional characters only — never Simplified Chinese.",
            _ => $" Target language is {tgtName}.",
        };
        return $"You are a professional {srcCode} to {tgtCode} translator for subtitles." +
               scriptRule +
               " Translate each numbered line accurately and naturally." +
               " Output only the translations, no explanations." +
               " Strict format per line: index|translation. Do not merge lines. Do not invent names.";
    }

    public static string Murasaki(string? targetLang)
    {
        var tgt = TranslateTargetCodes.Normalize(targetLang);
        var script = tgt == TranslateTargetCodes.ZhHant
            ? "请使用繁体中文（繁體），不要使用简体。"
            : "请使用简体中文，不要使用繁体。";
        return "你是一位精通中日双语的资深ACGN翻译家，擅长轻小说、动画与游戏台词的日译中。" +
               script +
               "将每行日文译为流畅自然的中文，贴合二次元语境与人称。" +
               "不要使用思维链，不要输出<think>标签、分析或解释，只输出译文。" +
               "严格按行输出：序号|译文。不要合并行，不要编造人名。";
    }

    private static string NormalizeSource(string? raw)
    {
        var t = (raw ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "" or "auto" => "auto",
            "ja" or "jp" or "japanese" => "ja",
            "ko" or "kr" or "korean" => "ko",
            "en" or "eng" or "english" => "en",
            "es" or "spa" or "spanish" => "es",
            "zh" or "cn" or "chinese" => "zh",
            _ => t,
        };
    }

    private static string IsoSource(string src) => src switch
    {
        "ja" => "ja",
        "ko" => "ko",
        "en" => "en",
        "es" => "es",
        "zh" => "zh",
        _ => "auto",
    };

    private static string IsoTarget(string tgt) => tgt switch
    {
        TranslateTargetCodes.Ja => "ja",
        TranslateTargetCodes.Ko => "ko-KR",
        TranslateTargetCodes.En => "en",
        TranslateTargetCodes.Es => "es",
        TranslateTargetCodes.ZhHant => "zh-Hant",
        _ => "zh-CN",
    };

    private static string EnglishLabel(string tgt) => tgt switch
    {
        TranslateTargetCodes.ZhHant => "Traditional Chinese",
        TranslateTargetCodes.En => "English",
        TranslateTargetCodes.Es => "Spanish",
        TranslateTargetCodes.Ja => "Japanese",
        TranslateTargetCodes.Ko => "Korean",
        _ => "Simplified Chinese",
    };
}
