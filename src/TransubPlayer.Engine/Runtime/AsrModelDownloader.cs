using System.Globalization;

namespace TransubPlayer.Engine.Runtime;

internal static class AsrModelDownloader
{
    public const string TurboFileName = "ggml-large-v3-turbo.bin";
    public const string TurboRelativePath =
        "sandrohanea/whisper.net/resolve/v4/classic/ggml-large-v3-turbo.bin";

    public const string OfficialBase = "https://huggingface.co";
    public const string ChinaMirrorBase = "https://hf-mirror.com";

    /// <summary>Rough lower bound for a complete turbo GGML (~1.6GB).</summary>
    public const long MinCompleteBytes = 1_400_000_000;

    public static bool IsTurboInstalled(string dataRoot)
    {
        try
        {
            var path = EnginePaths.TurboModelPath(dataRoot);
            return File.Exists(path) && new FileInfo(path).Length >= MinCompleteBytes;
        }
        catch
        {
            return false;
        }
    }

    public static async Task EnsureTurboAsync(
        string dataRoot,
        Action<string> status,
        CancellationToken ct)
    {
        if (IsTurboInstalled(dataRoot))
            return;

        var dest = EnginePaths.TurboModelPath(dataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        status("downloading_asr_model");

        var tmp = dest + ".partial";
        Exception? last = null;
        foreach (var url in CandidateUrls())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                status($"downloading_asr_model:0MB");
                await DownloadToFileAsync(url, tmp, status, ct).ConfigureAwait(false);

                if (File.Exists(dest))
                    File.Delete(dest);
                File.Move(tmp, dest);

                if (!IsTurboInstalled(dataRoot))
                    throw new InvalidOperationException("asr_model_incomplete");
                status("asr_model_ready");
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
                status("download_retry:" + ShortHost(url));
            }
        }

        throw new InvalidOperationException(
            "download_failed:" + (last?.Message ?? "all_mirrors_failed"));
    }

    private static IEnumerable<string> CandidateUrls()
    {
        var env = Environment.GetEnvironmentVariable("TRANSUB_HF_ENDPOINT")
                  ?? Environment.GetEnvironmentVariable("HF_ENDPOINT");
        var preferred = string.IsNullOrWhiteSpace(env)
            ? (IsMainlandChina() ? ChinaMirrorBase : OfficialBase)
            : env.Trim().TrimEnd('/');

        var alt = preferred.Contains("hf-mirror", StringComparison.OrdinalIgnoreCase)
            ? OfficialBase
            : ChinaMirrorBase;

        yield return preferred + "/" + TurboRelativePath;
        yield return alt + "/" + TurboRelativePath;
        // Final hard-coded fallbacks if env pointed somewhere else.
        if (!preferred.Equals(OfficialBase, StringComparison.OrdinalIgnoreCase)
            && !alt.Equals(OfficialBase, StringComparison.OrdinalIgnoreCase))
            yield return OfficialBase + "/" + TurboRelativePath;
        if (!preferred.Equals(ChinaMirrorBase, StringComparison.OrdinalIgnoreCase)
            && !alt.Equals(ChinaMirrorBase, StringComparison.OrdinalIgnoreCase))
            yield return ChinaMirrorBase + "/" + TurboRelativePath;
    }

    private static async Task DownloadToFileAsync(
        string url,
        string tmpPath,
        Action<string> status,
        CancellationToken ct)
    {
        await using var output = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var http = new HttpClient { Timeout = TimeSpan.FromHours(2) };
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength;
        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);

        var buffer = new byte[1024 * 256];
        long written = 0;
        int read;
        var lastStatus = DateTime.UtcNow;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            if ((DateTime.UtcNow - lastStatus).TotalSeconds >= 1.5)
            {
                lastStatus = DateTime.UtcNow;
                if (total is > 0)
                {
                    var pct = (int)Math.Clamp(100.0 * written / total.Value, 0, 99);
                    status($"downloading_asr_model:{written / (1024 * 1024)}MB/{total.Value / (1024 * 1024)}MB:{pct}%");
                }
                else
                {
                    status($"downloading_asr_model:{written / (1024 * 1024)}MB");
                }
            }
        }

        await output.FlushAsync(ct).ConfigureAwait(false);
        if (written < MinCompleteBytes)
            throw new InvalidOperationException($"asr_model_too_small:{written}");
    }

    private static string ShortHost(string url)
    {
        try { return new Uri(url).Host; }
        catch { return "mirror"; }
    }

    /// <summary>Mainland China → prefer hf-mirror (same heuristic as Windows HfEndpoints).</summary>
    internal static bool IsMainlandChina()
    {
        try
        {
            if (string.Equals(RegionInfo.CurrentRegion.TwoLetterISORegionName, "CN", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { /* ignore */ }

        try
        {
            var id = TimeZoneInfo.Local.Id;
            if (id.Contains("China Standard Time", StringComparison.OrdinalIgnoreCase)
                || id.Equals("Asia/Shanghai", StringComparison.OrdinalIgnoreCase)
                || id.Equals("Asia/Chongqing", StringComparison.OrdinalIgnoreCase)
                || id.Equals("Asia/Harbin", StringComparison.OrdinalIgnoreCase)
                || id.Equals("Asia/Urumqi", StringComparison.OrdinalIgnoreCase))
            {
                if (id.Contains("Hong Kong", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("Macau", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("Macao", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("Taipei", StringComparison.OrdinalIgnoreCase)
                    || id.Equals("Asia/Hong_Kong", StringComparison.OrdinalIgnoreCase)
                    || id.Equals("Asia/Macau", StringComparison.OrdinalIgnoreCase)
                    || id.Equals("Asia/Taipei", StringComparison.OrdinalIgnoreCase))
                    return false;
                return true;
            }
        }
        catch { /* ignore */ }

        return false;
    }
}
