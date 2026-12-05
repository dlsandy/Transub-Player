namespace TransubPlayer.Core.Asr;

/// <summary>Map UI / job language tags to Whisper.net language codes.</summary>
public static class WhisperLanguageCodes
{
    public static string MapToWhisper(string? language)
    {
        var l = (language ?? "").Trim().ToLowerInvariant();
        return l switch
        {
            "" or "auto" => "auto",
            "zh" or "zh-cn" or "zh-hans" or "zh_cn" or "zh_hans" or "chinese" or "cn" => "zh",
            "ja" or "jp" or "japanese" => "ja",
            "ko" or "kr" or "korean" => "ko",
            "en" or "eng" or "english" => "en",
            "es" or "spa" or "spanish" or "español" or "espanol" => "es",
            _ => l.Length is > 0 and <= 3 ? l : "auto",
        };
    }
}
