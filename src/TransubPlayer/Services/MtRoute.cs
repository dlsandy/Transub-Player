using TransubPlayer.Core;

namespace TransubPlayer.Services;

/// <summary>Runtime translation direction. Off when disabled, same-language, or unknown.</summary>
internal readonly record struct MtRoute(string? Source, string? Target, string ContentProfile = "general")
{
    public static MtRoute Off { get; } = new(null, null, "general");

    /// <summary>
    /// Must not fold target via <see cref="SourceLanguages.EqualsLang"/> —
    /// that maps <c>zh-Hant</c> → <c>zh</c> and would kill 简→繁.
    /// </summary>
    public bool IsOff => !MtDirection.NeedsTranslation(Source, Target);

    public static MtRoute Resolve(string? sourceLanguage, string? translateTarget, string? contentProfile = null)
    {
        var src = SourceLanguages.Normalize(sourceLanguage);
        var tgt = TranslateTargets.Normalize(translateTarget);
        if (!MtDirection.NeedsTranslation(src, tgt))
            return Off;
        return new MtRoute(src, tgt, string.IsNullOrWhiteSpace(contentProfile) ? "general" : contentProfile.Trim());
    }

    public static bool WantsTranslation(MtRoute route) => !route.IsOff;
}
