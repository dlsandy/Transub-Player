using System.Text;

namespace TransubPlayer.Core.Subtitles;

/// <summary>Shared SRT writers for preview artifacts (atomic replace optional for FileSystemWatcher safety).</summary>
public static class SrtWriter
{
    public static void WriteSource(string path, IEnumerable<SubtitleCue> cues, bool atomicReplace = true)
        => Write(path, cues, mode: WriteMode.Source, atomicReplace);

    public static void WriteTranslated(string path, IEnumerable<SubtitleCue> cues, bool atomicReplace = true)
        => Write(path, cues, mode: WriteMode.Translated, atomicReplace);

    public static void WriteDual(string path, IEnumerable<SubtitleCue> cues, bool atomicReplace = true)
        => Write(path, cues, mode: WriteMode.Dual, atomicReplace);

    private enum WriteMode { Source, Translated, Dual }

    private static void Write(string path, IEnumerable<SubtitleCue> cues, WriteMode mode, bool atomicReplace)
    {
        var sb = new StringBuilder();
        var n = 0;
        foreach (var c in cues)
        {
            var body = FormatBody(c, mode);
            if (string.IsNullOrWhiteSpace(body)) continue;
            n++;
            sb.Append(n).Append('\n');
            sb.Append(SrtTimestamp.Format(c.Start)).Append(" --> ").Append(SrtTimestamp.Format(c.End)).Append('\n');
            sb.Append(body.Replace("\r\n", "\n", StringComparison.Ordinal)).Append("\n\n");
        }

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var payload = sb.ToString();
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (!atomicReplace)
        {
            File.WriteAllText(path, payload, utf8);
            return;
        }

        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, payload, utf8);
        try
        {
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    private static string FormatBody(SubtitleCue cue, WriteMode mode)
    {
        var src = (cue.Text ?? "").Trim();
        var zh = (cue.Zh ?? "").Trim();
        return mode switch
        {
            WriteMode.Source => src,
            WriteMode.Translated => string.IsNullOrWhiteSpace(zh) ? src : zh,
            WriteMode.Dual =>
                string.IsNullOrWhiteSpace(zh)
                    ? src
                    : (string.IsNullOrWhiteSpace(src) ? zh : zh + "\n" + src),
            _ => src,
        };
    }
}
