namespace TransubPlayer.Engine.Runtime;

/// <summary>Wire token for model downloads: <c>receivedBytes/totalBytes/percent</c>. Percent is -1 when total is unknown.</summary>
internal static class DownloadProgressToken
{
    public static string Format(long written, long? total)
    {
        if (total is > 0)
        {
            var pct = (int)Math.Clamp(Math.Floor(100.0 * written / total.Value), 0, 99);
            return $"{written}/{total.Value}/{pct}";
        }

        return $"{written}/0/-1";
    }
}
