namespace TransubPlayer.Core;

/// <summary>
/// Whether preview MT should run for already-normalized source / target codes.
/// Source codes: <c>auto</c> | <c>ja</c> | <c>ko</c> | <c>en</c> | <c>es</c> | <c>zh</c>.
/// Target codes: <see cref="TranslateTargetCodes"/>.
/// </summary>
public static class MtDirection
{
    /// <summary>
    /// True when a translation (or zh→zh-Hant script) pass is needed.
    /// <c>zh</c> → <c>zh-Hant</c> is never identity.
    /// </summary>
    public static bool NeedsTranslation(string? sourceLang, string? targetCode)
    {
        if (string.IsNullOrWhiteSpace(sourceLang) || string.IsNullOrWhiteSpace(targetCode))
            return false;

        var src = sourceLang.Trim();
        var tgt = targetCode.Trim();

        // Script conversion, not same-language skip.
        if (string.Equals(tgt, TranslateTargetCodes.ZhHant, StringComparison.OrdinalIgnoreCase))
            return true;

        // auto source: still translate with generic prompts.
        if (string.Equals(src, "auto", StringComparison.OrdinalIgnoreCase))
            return true;

        return !string.Equals(src, tgt, StringComparison.OrdinalIgnoreCase);
    }
}
