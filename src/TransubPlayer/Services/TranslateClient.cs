using System.Net.Http;
using TransubPlayer.Core.Mt;

namespace TransubPlayer.Services;

/// <summary>
/// Windows MT facade: rich prompts stay here; HTTP + numbered parse live in Core
/// <see cref="OpenAiNumberedMtClient"/> / <see cref="NumberedMtResponseParser"/>.
/// </summary>
internal sealed class TranslateClient : IDisposable
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(90) };

    private readonly OpenAiNumberedMtClient _mt;

    /// <summary>llama-server root (no <c>/v1</c>) for settings display / spawn helpers.</summary>
    public string BaseUrl => _mt.ServerRoot;

    public TranslateClient(string baseUrl, HttpClient? http = null)
    {
        // Always inject HttpClient so Core client does not own/dispose the shared handler.
        _mt = new OpenAiNumberedMtClient(baseUrl, http: http ?? SharedHttp);
    }

    /// <summary>Preferred factory — reuses the shared handler; Dispose is a no-op for HTTP.</summary>
    public static TranslateClient ForUrl(string baseUrl) => new(baseUrl);

    public Task<bool> IsReadyAsync(CancellationToken ct) => _mt.IsReadyAsync(ct);

    public async Task<string> TranslateBatchAsync(
        IReadOnlyList<string> lines,
        CancellationToken ct,
        MtRoute route = default,
        string? contentProfile = null,
        string? translateModelId = null)
    {
        if (lines.Count == 0) return "";
        if (route.IsOff)
            route = MtRoute.Resolve(SourceLanguages.Ja, TranslateTargets.Zh, contentProfile);
        var profile = contentProfile ?? route.ContentProfile;
        var prompt = SystemPrompt(route, profile, translateModelId);
        return await _mt.CompleteNumberedAsync(lines, prompt, ct).ConfigureAwait(false);
    }

    public static Dictionary<int, string> ParseNumbered(string raw, int expected)
        => NumberedMtResponseParser.ParseToMap(MtReasoningStripper.Strip(raw), expected);

    public static string StripReasoning(string? raw) => MtReasoningStripper.Strip(raw);

    private static string SystemPrompt(MtRoute route, string? contentProfile, string? translateModelId)
    {
        if (TranslateModels.IsMurasaki(translateModelId))
            return MurasakiPrompt(route, contentProfile);
        return TranslateGemmaPrompt(route, contentProfile);
    }

    private static string TranslateGemmaPrompt(MtRoute route, string? contentProfile)
    {
        var src = SourceLanguages.Normalize(route.Source);
        var tgt = TranslateTargets.Normalize(route.Target);
        var srcCode = IsoLangCode(src, isSource: true);
        var tgtCode = IsoLangCode(tgt, isSource: false);
        var tgtName = TranslateTargets.EnglishLabel(tgt);
        var soft = ReleaseFeatures.TranslatePrompt.SoftSuffix(contentProfile, murasaki: false);
        var scriptRule = tgt switch
        {
            TranslateTargets.Ko =>
                " Target language is Korean. Write Hangul (한글) only — never Chinese characters, never Japanese.",
            TranslateTargets.Es =>
                " Target language is Spanish. Write Spanish in Latin script only — never Chinese, Japanese, or Korean characters.",
            TranslateTargets.PtBr =>
                " Target language is Brazilian Portuguese (pt-BR). Write Portuguese in Latin script only — prefer Brazilian vocabulary and spelling.",
            TranslateTargets.Ru =>
                " Target language is Russian. Write Cyrillic (кириллица) only — never Latin transcription as the main text.",
            TranslateTargets.Zh =>
                " Target language is Simplified Chinese (简体). Use simplified characters only — never Traditional Chinese.",
            TranslateTargets.ZhHant =>
                " Target language is Traditional Chinese (繁體). Use traditional characters only — never Simplified Chinese.",
            _ => $" Target language is {tgtName}.",
        };
        return $"You are a professional {srcCode} to {tgtCode} translator for subtitles." +
               scriptRule +
               " Translate each numbered line accurately and naturally." +
               soft +
               " Output only the translations, no explanations." +
               " Strict format per line: index|translation. Do not merge lines. Do not invent names.";
    }

    private static string MurasakiPrompt(MtRoute route, string? contentProfile)
    {
        var tgt = TranslateTargets.Normalize(route.Target);
        var script = tgt == TranslateTargets.ZhHant
            ? "请使用繁体中文（繁體），不要使用简体。"
            : "请使用简体中文，不要使用繁体。";
        var soft = ReleaseFeatures.TranslatePrompt.SoftSuffix(contentProfile, murasaki: true);
        return "你是一位精通中日双语的资深ACGN翻译家，擅长轻小说、动画与游戏台词的日译中。" +
               script +
               "将每行日文译为流畅自然的中文，贴合二次元语境与人称。" +
               soft +
               "不要使用思维链，不要输出<think>标签、分析或解释，只输出译文。" +
               "严格按行输出：序号|译文。不要合并行，不要编造人名。";
    }

    private static string IsoLangCode(string lang, bool isSource)
    {
        var t = isSource ? SourceLanguages.Normalize(lang) : TranslateTargets.Normalize(lang);
        if (!isSource)
        {
            return t switch
            {
                TranslateTargets.Ja => "ja",
                TranslateTargets.Ko => "ko-KR",
                TranslateTargets.En => "en",
                TranslateTargets.Es => "es",
                TranslateTargets.PtBr => "pt-BR",
                TranslateTargets.Ru => "ru",
                TranslateTargets.ZhHant => "zh-TW",
                TranslateTargets.Zh => "zh-CN",
                _ => "en",
            };
        }

        return t switch
        {
            SourceLanguages.Ja => "ja",
            SourceLanguages.Ko => "ko",
            SourceLanguages.En => "en",
            SourceLanguages.Es => "es",
            SourceLanguages.Zh => "zh-CN",
            _ => "en",
        };
    }

    public void Dispose()
    {
        // Shared HttpClient is owned by this type statically; Core client does not dispose it.
    }
}
