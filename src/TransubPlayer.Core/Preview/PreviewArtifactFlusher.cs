using TransubPlayer.Core.Subtitles;

namespace TransubPlayer.Core.Preview;

/// <summary>
/// Write preview sidecar set under <see cref="PreviewLayout"/> after each ASR/MT window.
/// Used by Engine; Windows may flush source-only via <see cref="SrtWriter"/> while MT runs async.
/// </summary>
public static class PreviewArtifactFlusher
{
    public static void FlushAll(
        string dataRoot,
        string mediaPath,
        string? translateTarget,
        IReadOnlyList<SubtitleCue> cues,
        bool atomicReplace = true)
    {
        var source = PreviewLayout.SourceSrt(dataRoot, mediaPath);
        var translated = PreviewLayout.TranslatedPreviewSrt(dataRoot, mediaPath, translateTarget);
        var dual = PreviewLayout.DualSrt(dataRoot, mediaPath);
        var display = PreviewLayout.DisplaySrt(dataRoot, mediaPath);

        SrtWriter.WriteSource(source, cues, atomicReplace);
        if (SubtitleFrontier.HasTranslated(cues))
        {
            SrtWriter.WriteTranslated(translated, cues, atomicReplace);
            SrtWriter.WriteDual(dual, cues, atomicReplace);
            SrtWriter.WriteTranslated(display, cues, atomicReplace);
        }
        else
        {
            SrtWriter.WriteSource(display, cues, atomicReplace);
        }
    }
}
