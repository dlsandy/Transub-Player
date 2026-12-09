using System.Globalization;

namespace TransubPlayer.Core.Libmpv;

/// <summary>
/// Short-lived headless libmpv sessions for duration probe, PCM extract, encode/remux.
/// No video output; safe to run beside a playback <see cref="LibmpvCore"/>.
/// </summary>
public static class LibmpvHeadless
{
    public static double? ProbeDuration(
        string mediaPath,
        string? dllPath = null,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var core = CreateHeadless(dllPath, httpHeaders, network: IsRemote(mediaPath), oneShot: true);
        // Silent probe — never decode video or open the default audio device over the movie.
        core.SetOption("vid", "no");
        core.SetOption("aid", "no");
        core.SetOption("ao", "null");
        core.SetOption("pause", "yes");
        core.Initialize();
        ApplyHttpHeadersAfterInit(core, httpHeaders);
        if (!core.TryCommand("loadfile", mediaPath, "replace"))
            return null;

        // Cold opens / MPEG-TS often need longer than 2s before duration is known.
        for (var i = 0; i < 400; i++)
        {
            ct.ThrowIfCancellationRequested();
            core.DrainEvents();
            var d = core.GetDouble("duration");
            if (d is > 0)
                return d.Value;
            Thread.Sleep(25);
        }

        return core.GetDouble("duration");
    }

    public static async Task<double?> ProbeDurationAsync(
        string mediaPath,
        string? dllPath = null,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        CancellationToken ct = default)
        => await Task.Run(() => ProbeDuration(mediaPath, dllPath, httpHeaders, ct), ct).ConfigureAwait(false);

    public static async Task ExtractWavAsync(
        string mediaPath,
        string wavPath,
        double startSec,
        double durationSec,
        string? dllPath = null,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var core = CreateHeadless(dllPath, httpHeaders, network: IsRemote(mediaPath), oneShot: true);
            core.SetOption("vid", "no");
            core.SetOption("ao", "pcm");
            core.SetOption("ao-pcm-file", wavPath);
            core.SetOption("ao-pcm-waveheader", "yes");
            core.SetOption("af", "aresample=16000,format=s16");
            core.SetOption("audio-channels", "mono");
            if (startSec > 0.05)
                core.SetOption("start", startSec.ToString("0.###", CultureInfo.InvariantCulture));
            if (durationSec > 0)
                core.SetOption("length", durationSec.ToString("0.###", CultureInfo.InvariantCulture));
            if (IsRemote(mediaPath))
                core.SetOption("demuxer-readahead-secs", "20");

            core.Initialize();
            ApplyHttpHeadersAfterInit(core, httpHeaders);
            if (!core.TryCommand("loadfile", mediaPath, "replace"))
                throw new InvalidOperationException("libmpv loadfile failed");

            // 50ms polls: allow ~2.5× realtime + margin so slow demux still finishes.
            var maxIters = durationSec > 0
                ? Math.Max((int)(durationSec * 50) + 200, 600)
                : 4800;
            WaitUntilDone(core, wavPath, minBytes: 1024, maxIters: maxIters, ct);
            try { core.Command("quit"); } catch { /* ignore */ }
            // PCM AO may flush the WAV header after eof/quit.
            WaitForStableSize(wavPath, minBytes: 1024, maxMs: 800, ct);
        }, ct).ConfigureAwait(false);

        if (!File.Exists(wavPath) || new FileInfo(wavPath).Length < 1024)
            throw new InvalidOperationException("wav_extract_failed");
    }

    public static async Task EncodeAsync(
        string mediaPath,
        string outputPath,
        double startSec,
        double endSec,
        bool includeAudio,
        string? dllPath = null,
        CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var core = new LibmpvCore();
            core.Create(dllPath, forRender: false, oneShot: true);
            core.SetOption("hwdec", "no");
            core.SetOption("sid", "no");
            core.SetOption("start", startSec.ToString("0.###", CultureInfo.InvariantCulture));
            core.SetOption("end", endSec.ToString("0.###", CultureInfo.InvariantCulture));
            core.SetOption("o", outputPath);
            core.SetOption("of", "matroska");
            core.SetOption("ovc", "libx264");
            // Single key/value set — client API set_option does not append -add suffixes reliably.
            core.SetOption("ovcopts", "preset=veryfast,crf=20");
            if (includeAudio)
            {
                core.SetOption("oac", "aac");
                core.SetOption("oacopts", "b=160k");
            }
            else
            {
                core.SetOption("aid", "no");
            }

            core.Initialize();
            if (!core.TryCommand("loadfile", mediaPath, "replace"))
                throw new InvalidOperationException("libmpv encode loadfile failed");

            var span = Math.Max(0.1, endSec - startSec);
            var maxIters = Math.Clamp((int)(span * 40) + 120, 120, 12000);
            WaitUntilDone(core, outputPath, minBytes: 1, maxIters: maxIters, ct);
            try { core.Command("quit"); } catch { /* ignore */ }
        }, ct).ConfigureAwait(false);

        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length <= 0)
            throw new InvalidOperationException("encode_failed");
    }

    public static async Task RemuxAsync(
        string inputPath,
        string outputPath,
        string format,
        string? dllPath = null,
        CancellationToken ct = default)
    {
        var of = format.Equals("mp4", StringComparison.OrdinalIgnoreCase) ? "mp4"
            : format.Equals("matroska", StringComparison.OrdinalIgnoreCase) ? "matroska"
            : "mpegts";

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var core = new LibmpvCore();
            core.Create(dllPath, forRender: false, oneShot: true);
            core.SetOption("demuxer-lavf-o", "fflags=+genpts+discardcorrupt");
            core.SetOption("o", outputPath);
            core.SetOption("of", of);
            core.SetOption("ovc", "copy");
            core.SetOption("oac", "copy");
            core.Initialize();
            if (!core.TryCommand("loadfile", inputPath, "replace"))
                throw new InvalidOperationException("libmpv remux loadfile failed");

            WaitUntilDone(core, outputPath, minBytes: 1, maxIters: 6000, ct);
            try { core.Command("quit"); } catch { /* ignore */ }
        }, ct).ConfigureAwait(false);

        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length <= 0)
            throw new InvalidOperationException("remux_failed");
    }

    private static void WaitUntilDone(
        LibmpvCore core,
        string outputPath,
        long minBytes,
        int maxIters,
        CancellationToken ct)
    {
        long lastSize = -1;
        var stable = 0;
        for (var i = 0; i < maxIters; i++)
        {
            ct.ThrowIfCancellationRequested();
            core.DrainEvents();
            if (!core.IsAlive) return;

            var eof = core.GetFlag("eof-reached") == true;
            if (File.Exists(outputPath))
            {
                var size = new FileInfo(outputPath).Length;
                if (size >= minBytes)
                {
                    if (size == lastSize) stable++;
                    else { stable = 0; lastSize = size; }

                    // Prefer eof-reached — core-idle is also true while seeking / before playback.
                    if (stable >= 4 && eof)
                        return;
                }
            }

            if (eof && stable >= 2)
                return;

            Thread.Sleep(50);
        }
    }

    private static void WaitForStableSize(string path, long minBytes, int maxMs, CancellationToken ct)
    {
        if (!File.Exists(path)) return;
        long last = -1;
        var stable = 0;
        var waited = 0;
        while (waited < maxMs)
        {
            ct.ThrowIfCancellationRequested();
            var size = new FileInfo(path).Length;
            if (size >= minBytes)
            {
                if (size == last) stable++;
                else { stable = 0; last = size; }
                if (stable >= 2) return;
            }

            Thread.Sleep(50);
            waited += 50;
        }
    }

    private static LibmpvCore CreateHeadless(
        string? dllPath,
        IReadOnlyDictionary<string, string>? httpHeaders,
        bool network,
        bool oneShot)
    {
        var core = new LibmpvCore();
        core.Create(dllPath, forRender: false, oneShot: oneShot);
        core.SetOption("hwdec", "no");
        if (network)
            core.SetOption("network-timeout", "30");
        ApplyHttpHeaderOptions(core, httpHeaders);
        return core;
    }

    private static void ApplyHttpHeaderOptions(LibmpvCore core, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0) return;
        if (headers.TryGetValue("Referer", out var referer) && !string.IsNullOrWhiteSpace(referer))
            core.SetOption("referrer", referer.Trim());
        if (headers.TryGetValue("User-Agent", out var ua) && !string.IsNullOrWhiteSpace(ua))
            core.SetOption("user-agent", ua.Trim());
        // Custom headers must use change-list after initialize — http-header-fields-append is CLI-only.
    }

    private static void ApplyHttpHeadersAfterInit(LibmpvCore core, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0) return;
        core.TryCommand("change-list", "http-header-fields", "clr");
        foreach (var kv in headers)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                continue;
            core.TryCommand("change-list", "http-header-fields", "append", $"{kv.Key}: {kv.Value.Trim()}");
        }
    }

    private static bool IsRemote(string path)
        => path.Contains("://", StringComparison.Ordinal);
}
