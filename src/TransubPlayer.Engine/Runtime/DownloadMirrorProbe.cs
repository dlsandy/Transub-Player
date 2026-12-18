using System.Net;
using System.Net.Http.Headers;

namespace TransubPlayer.Engine.Runtime;

/// <summary>
/// Short ranged read of each candidate before a multi-gigabyte download.
/// Unreachable hosts (huggingface.co from mainland China) are dropped when any mirror responds.
/// </summary>
internal static class DownloadMirrorProbe
{
    private const int SampleBytes = 128 * 1024;
    private static readonly TimeSpan ProbeBudget = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan GraceAfterFirstHit = TimeSpan.FromMilliseconds(2500);

    /// <summary>
    /// Status tokens: <c>probe:host,host</c>, <c>probe_pick:host:bytesPerSec:skipped</c>, <c>probe_none</c>.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RankAsync(
        IEnumerable<string> urls,
        Action<string>? report,
        CancellationToken ct)
    {
        var list = urls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (list.Count == 0) return list;

        report?.Invoke("probe:" + string.Join(",", list.Select(Host)));

        using var budget = new CancellationTokenSource(ProbeBudget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, budget.Token);
        var tasks = list.Select(url => ProbeOneAsync(url, ct, linked.Token)).ToArray();
        var pending = new List<Task<ProbeHit>>(tasks);
        var hits = new List<ProbeHit>(list.Count);
        DateTime? firstSuccessUtc = null;

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var slice = firstSuccessUtc is { } at
                ? GraceAfterFirstHit - (DateTime.UtcNow - at)
                : ProbeBudget;
            if (slice <= TimeSpan.Zero) break;

            var finished = Task.WhenAny(pending);
            var gate = Task.Delay(slice, ct);
            if (await Task.WhenAny(finished, gate).ConfigureAwait(false) == gate)
            {
                ct.ThrowIfCancellationRequested();
                break;
            }

            var task = await finished.ConfigureAwait(false);
            pending.Remove(task);
            var hit = await task.ConfigureAwait(false);
            hits.Add(hit);
            if (hit.BytesPerSec > 0 && firstSuccessUtc is null)
                firstSuccessUtc = DateTime.UtcNow;
        }

        linked.Cancel();
        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* losers */ }

        var reachable = hits
            .Where(h => h.BytesPerSec > 0)
            .OrderByDescending(h => h.BytesPerSec)
            .ToList();
        if (reachable.Count == 0)
        {
            report?.Invoke("probe_none");
            return list;
        }

        var skipped = list
            .Where(url => reachable.All(h => !string.Equals(h.Url, url, StringComparison.OrdinalIgnoreCase)))
            .Select(Host)
            .ToList();
        var best = reachable[0];
        report?.Invoke($"probe_pick:{Host(best.Url)}:{(long)best.BytesPerSec}:{string.Join(",", skipped)}");
        return reachable.Select(h => h.Url).ToList();
    }

    public static HttpClient CreateDownloadClient(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        var http = new HttpClient(handler) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TransubPlayer", "2.0"));
        return http;
    }

    private readonly record struct ProbeHit(string Url, double BytesPerSec);

    private static async Task<ProbeHit> ProbeOneAsync(string url, CancellationToken outer, CancellationToken probe)
    {
        try
        {
            var handler = new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(4),
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.None,
            };
            using var http = new HttpClient(handler) { Timeout = ProbeBudget };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TransubPlayer", "2.0"));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new RangeHeaderValue(0, SampleBytes - 1);

            var started = DateTime.UtcNow;
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, probe)
                .ConfigureAwait(false);
            if ((int)resp.StatusCode >= 400)
                return new ProbeHit(url, 0);
            if (IsHtml(resp.Content.Headers.ContentType?.MediaType))
                return new ProbeHit(url, 0);

            await using var input = await resp.Content.ReadAsStreamAsync(probe).ConfigureAwait(false);
            var buffer = new byte[SampleBytes];
            var filled = 0;
            while (filled < buffer.Length)
            {
                var n = await input.ReadAsync(buffer.AsMemory(filled), probe).ConfigureAwait(false);
                if (n <= 0) break;
                filled += n;
            }

            if (filled < 4096 || LooksLikeHtml(buffer, filled))
                return new ProbeHit(url, 0);

            var seconds = Math.Max(0.05, (DateTime.UtcNow - started).TotalSeconds);
            return new ProbeHit(url, filled / seconds);
        }
        catch (OperationCanceledException) when (outer.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new ProbeHit(url, 0);
        }
    }

    private static bool IsHtml(string? mediaType)
        => mediaType is not null
           && mediaType.Contains("html", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeHtml(byte[] buffer, int length)
    {
        var n = Math.Min(length, 64);
        var head = System.Text.Encoding.ASCII.GetString(buffer, 0, n).TrimStart();
        return head.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
               || head.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
               || head.StartsWith("<head", StringComparison.OrdinalIgnoreCase);
    }

    private static string Host(string url)
    {
        try { return new Uri(url).Host; }
        catch { return "mirror"; }
    }
}
