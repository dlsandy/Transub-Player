using TransubPlayer.Core;

namespace TransubPlayer.Services;

/// <summary>
/// Windows facade over Core <see cref="PreviewLayout"/> using <see cref="AppPaths.AppDataDir"/> as data root.
/// Do not reimplement hash / stem / filename rules here — change Core instead.
/// </summary>
internal static class PreviewPaths
{
    private static string DataRoot => AppPaths.AppDataDir;

    public static string OutDir(string mediaPath)
        => PreviewLayout.OutDir(DataRoot, mediaPath);

    public static string Stem(string mediaPath)
        => PreviewLayout.Stem(mediaPath);

    public static string SourceSrt(string mediaPath)
        => PreviewLayout.SourceSrt(DataRoot, mediaPath);

    public static string ZhSrt(string mediaPath)
        => TranslatedPreviewSrt(mediaPath, TranslateTargets.Zh);

    public static string TranslatedPreviewSrt(string mediaPath, string? translateTarget)
        => PreviewLayout.TranslatedPreviewSrt(DataRoot, mediaPath, translateTarget);

    public static string TranslationCachePath(string mediaPath, string? translateTarget)
        => PreviewLayout.TranslationCachePath(DataRoot, mediaPath, translateTarget);

    public static string DualSrt(string mediaPath)
        => PreviewLayout.DualSrt(DataRoot, mediaPath);

    public static string DisplaySrt(string mediaPath)
        => PreviewLayout.DisplaySrt(DataRoot, mediaPath);

    public static string AsrDoneMarker(string mediaPath)
        => PreviewLayout.AsrDoneMarker(DataRoot, mediaPath);

    public static bool HasReadyAsr(string mediaPath)
        => PreviewLayout.HasReadyAsr(DataRoot, mediaPath);

    public static void MarkAsrDone(string mediaPath)
        => PreviewLayout.MarkAsrDone(DataRoot, mediaPath);

    public static void ClearAsrDone(string mediaPath)
        => PreviewLayout.ClearAsrDone(DataRoot, mediaPath);

    public static void InvalidatePreviewOutputs(string mediaPath)
        => PreviewLayout.InvalidatePreviewOutputs(DataRoot, mediaPath);

    public static string HashName(string path)
        => PreviewLayout.HashName(path);
}
