using System.Security.Cryptography;
using System.Text;

namespace TransubPlayer.Core;

/// <summary>
/// Single-source preview ASR/MT output layout for Windows (in-proc) and Engine (Mac sidecar):
/// <c>{dataRoot}/preview/{hash12}/…</c>.
/// </summary>
public static class PreviewLayout
{
    public static string HashName(string mediaPath)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(mediaPath.ToLowerInvariant()));
        return Convert.ToHexString(bytes)[..12];
    }

    public static string OutDir(string dataRoot, string mediaPath)
        => Path.Combine(dataRoot, "preview", HashName(mediaPath));

    /// <summary>
    /// Portable stem for preview SRT names. URLs / capture schemes (<c>://</c>) → <c>stream</c>.
    /// </summary>
    public static string Stem(string mediaPath)
    {
        if (string.IsNullOrWhiteSpace(mediaPath))
            return "media";
        // Remote / screen-capture / lavfi — not a filesystem stem.
        if (mediaPath.Contains("://", StringComparison.Ordinal))
            return "stream";
        var stem = Path.GetFileNameWithoutExtension(mediaPath);
        return string.IsNullOrWhiteSpace(stem) ? "media" : stem;
    }

    public static string SourceSrt(string dataRoot, string mediaPath)
        => Path.Combine(OutDir(dataRoot, mediaPath), Stem(mediaPath) + ".srt");

    /// <summary>Translated preview for any MT target (default zh).</summary>
    public static string TranslatedPreviewSrt(string dataRoot, string mediaPath, string? translateTarget = null)
        => Path.Combine(
            OutDir(dataRoot, mediaPath),
            Stem(mediaPath) + $".{TranslateTargetCodes.FileSuffix(translateTarget)}.preview.srt");

    /// <summary>Legacy alias for Simplified Chinese preview.</summary>
    public static string ZhPreviewSrt(string dataRoot, string mediaPath)
        => TranslatedPreviewSrt(dataRoot, mediaPath, TranslateTargetCodes.Zh);

    public static string TranslationCachePath(string dataRoot, string mediaPath, string? translateTarget = null)
        => Path.Combine(
            OutDir(dataRoot, mediaPath),
            Stem(mediaPath) + $".{TranslateTargetCodes.FileSuffix(translateTarget)}.cache.json");

    public static string DualSrt(string dataRoot, string mediaPath)
        => Path.Combine(OutDir(dataRoot, mediaPath), Stem(mediaPath) + ".dual.preview.srt");

    public static string DisplaySrt(string dataRoot, string mediaPath)
        => Path.Combine(OutDir(dataRoot, mediaPath), Stem(mediaPath) + ".display.srt");

    public static string AsrDoneMarker(string dataRoot, string mediaPath)
        => Path.Combine(OutDir(dataRoot, mediaPath), "asr.done");

    public static bool HasReadyAsr(string dataRoot, string mediaPath)
    {
        try
        {
            if (!File.Exists(AsrDoneMarker(dataRoot, mediaPath))) return false;
            var srt = SourceSrt(dataRoot, mediaPath);
            return File.Exists(srt) && new FileInfo(srt).Length > 32;
        }
        catch
        {
            return false;
        }
    }

    public static void MarkAsrDone(string dataRoot, string mediaPath)
    {
        try
        {
            Directory.CreateDirectory(OutDir(dataRoot, mediaPath));
            File.WriteAllText(AsrDoneMarker(dataRoot, mediaPath), DateTime.UtcNow.ToString("O"));
        }
        catch
        {
            // ignore
        }
    }

    public static void ClearAsrDone(string dataRoot, string mediaPath)
    {
        try
        {
            var marker = AsrDoneMarker(dataRoot, mediaPath);
            if (File.Exists(marker))
                File.Delete(marker);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>Clear marker and preview SRT/cache files so a new run does not flash stale cues.</summary>
    public static void InvalidatePreviewOutputs(string dataRoot, string mediaPath)
    {
        ClearAsrDone(dataRoot, mediaPath);
        TryDelete(SourceSrt(dataRoot, mediaPath));
        foreach (var t in TranslateTargetCodes.All)
        {
            TryDelete(TranslatedPreviewSrt(dataRoot, mediaPath, t));
            TryDelete(TranslationCachePath(dataRoot, mediaPath, t));
        }
        TryDelete(DualSrt(dataRoot, mediaPath));
        TryDelete(DisplaySrt(dataRoot, mediaPath));
    }

    /// <summary>
    /// Derive dual sibling from an Engine-emitted translated preview path
    /// (<c>*.zh.preview.srt</c> / <c>*.en.preview.srt</c> → <c>*.dual.preview.srt</c>).
    /// </summary>
    public static string? DualSiblingOfTranslated(string? translatedPreviewPath)
    {
        if (string.IsNullOrWhiteSpace(translatedPreviewPath)) return null;
        const string marker = ".preview.srt";
        if (!translatedPreviewPath.EndsWith(marker, StringComparison.OrdinalIgnoreCase))
            return null;
        var withoutPreview = translatedPreviewPath[..^marker.Length]; // …/stem.zh
        var dot = withoutPreview.LastIndexOf('.');
        if (dot < 0) return null;
        return withoutPreview[..dot] + ".dual.preview.srt";
    }

    /// <summary>Derive dual sibling from a source SRT path (<c>stem.srt</c> → <c>stem.dual.preview.srt</c>).</summary>
    public static string? DualSiblingOfSource(string? sourceSrtPath)
    {
        if (string.IsNullOrWhiteSpace(sourceSrtPath)) return null;
        if (!sourceSrtPath.EndsWith(".srt", StringComparison.OrdinalIgnoreCase))
            return null;
        return sourceSrtPath[..^4] + ".dual.preview.srt";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // ignore
        }
    }
}
