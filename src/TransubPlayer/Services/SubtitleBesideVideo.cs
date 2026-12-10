namespace TransubPlayer.Services;

/// <summary>
/// Writes finished preview cues as sidecar .srt files next to the media
/// (same naming as manual export: <c>{stem}.srt</c>, <c>{stem}.{target}.srt</c>).
/// Preview cache under AppData is unchanged — this is an optional user-facing copy.
/// </summary>
internal static class SubtitleBesideVideo
{
    public static void TrySave(
        string mediaPath,
        AppSettings settings,
        IReadOnlyList<Cue> cues,
        Action<string>? log = null)
    {
        if (!settings.SaveSubtitleBesideVideo) return;
        if (string.IsNullOrWhiteSpace(mediaPath) || MediaSourceHelper.IsNonLocalMedia(mediaPath)) return;
        if (cues is null || cues.Count == 0) return;

        var dir = Path.GetDirectoryName(mediaPath);
        var stem = Path.GetFileNameWithoutExtension(mediaPath);
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(stem)) return;
        if (!Directory.Exists(dir)) return;

        try
        {
            var sourcePath = Path.Combine(dir, stem + ".srt");
            SubtitleFile.WriteDisplaySrt(sourcePath, cues, SubtitleDisplayMode.Source);

            var wroteTranslated = false;
            if (settings.TranslateEnabled
                && cues.Any(c => !PreviewTextSanitize.IsPlaceholderText(c.Zh)))
            {
                var suffix = TranslateTargets.FileSuffix(settings.TranslateTarget);
                var translatedPath = Path.Combine(dir, $"{stem}.{suffix}.srt");
                SubtitleFile.WriteDisplaySrt(translatedPath, cues, SubtitleDisplayMode.Zh);
                wroteTranslated = true;
            }

            log?.Invoke(wroteTranslated
                ? $"字幕已保存到视频目录 · {stem}.srt / {stem}.{TranslateTargets.FileSuffix(settings.TranslateTarget)}.srt"
                : $"字幕已保存到视频目录 · {stem}.srt");
        }
        catch (Exception ex)
        {
            log?.Invoke("保存字幕到视频目录失败 · " + ex.Message);
        }
    }

    /// <summary>Load cues from preview outputs and save beside the video when opted in.</summary>
    public static void TrySaveFromPreview(string mediaPath, AppSettings settings, Action<string>? log = null)
    {
        if (!settings.SaveSubtitleBesideVideo) return;
        if (string.IsNullOrWhiteSpace(mediaPath) || MediaSourceHelper.IsNonLocalMedia(mediaPath)) return;

        try
        {
            var source = PreviewPaths.SourceSrt(mediaPath);
            if (!File.Exists(source)) return;
            var cues = SubtitleFile.ParseSrt(source);
            if (cues.Count == 0) return;
            PlaylistPrefetch.ApplyTranslationCache(cues, mediaPath, settings.TranslateTarget);
            TrySave(mediaPath, settings, cues, log);
        }
        catch (Exception ex)
        {
            log?.Invoke("保存字幕到视频目录失败 · " + ex.Message);
        }
    }
}
