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
            // Stay below the playback/UI threads — same-file demux during ASR otherwise hitchs video.
            var prevPriority = Thread.CurrentThread.Priority;
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                ExtractWavCore(mediaPath, wavPath, startSec, durationSec, dllPath, httpHeaders, ct);
            }
            finally
            {
                try { Thread.CurrentThread.Priority = prevPriority; }
                catch { /* ignore */ }
            }
        }, ct).ConfigureAwait(false);

        if (!File.Exists(wavPath) || new FileInfo(wavPath).Length < 1024)
            throw new InvalidOperationException("wav_extract_failed");
    }

    private static void ExtractWavCore(
        string mediaPath,
        string wavPath,
        double startSec,
        double durationSec,
        string? dllPath,
        IReadOnlyDictionary<string, string>? httpHeaders,
        CancellationToken ct)
    {
        // Prefer untimed encode (fast). Fall back to ao=pcm + high speed if encode yields nothing
        // (some libmpv builds reject wav/pcm_s16le encode while pcm AO still works).
        if (TryExtractWavEncode(mediaPath, wavPath, startSec, durationSec, dllPath, httpHeaders, ct))
            return;

        TryDeleteQuiet(wavPath);
        ExtractWavPcmAo(mediaPath, wavPath, startSec, durationSec, dllPath, httpHeaders, ct);
    }

    private static bool TryExtractWavEncode(
        string mediaPath,
        string wavPath,
        double startSec,
        double durationSec,
        string? dllPath,
        IReadOnlyDictionary<string, string>? httpHeaders,
        CancellationToken ct)
    {
        using var core = CreateHeadless(dllPath, httpHeaders, network: IsRemote(mediaPath), oneShot: true);
        core.SetOption("vid", "no");
        core.SetOption("o", wavPath);
        core.SetOption("of", "wav");
        core.SetOption("oac", "pcm_s16le");
        core.SetOption("af", "aresample=16000,format=s16");
        core.SetOption("audio-channels", "mono");
        core.SetOption("hr-seek", "yes");
        ApplyExtractWindow(core, startSec, durationSec, IsRemote(mediaPath));

        core.Initialize();
        ApplyHttpHeadersAfterInit(core, httpHeaders);
        if (!core.TryCommand("loadfile", mediaPath, "replace"))
            return false;

        var expectedBytes = ExpectedPcmWavBytes(durationSec);
        var maxIters = durationSec > 0
            ? Math.Clamp((int)(durationSec * 20) + 80, 120, 2400)
            : 4800;
        WaitUntilDone(core, wavPath, minBytes: 1024, maxIters: maxIters, ct, expectedBytes);
        try { core.Command("quit"); } catch { /* ignore */ }
        WaitForStableSize(wavPath, minBytes: 1024, maxMs: 600, ct);
        return File.Exists(wavPath) && new FileInfo(wavPath).Length >= 1024;
    }

    private static void ExtractWavPcmAo(
        string mediaPath,
        string wavPath,
        double startSec,
        double durationSec,
        string? dllPath,
        IReadOnlyDictionary<string, string>? httpHeaders,
        CancellationToken ct)
    {
        using var core = CreateHeadless(dllPath, httpHeaders, network: IsRemote(mediaPath), oneShot: true);
        core.SetOption("vid", "no");
        core.SetOption("ao", "pcm");
        core.SetOption("ao-pcm-file", wavPath);
        core.SetOption("ao-pcm-waveheader", "yes");
        core.SetOption("af", "aresample=16000,format=s16");
        core.SetOption("audio-channels", "mono");
        // Dump faster than wall-clock so ASR extract does not hitch playback for full window length.
        core.SetOption("speed", "100");
        core.SetOption("audio-pitch-correction", "no");
        core.SetOption("hr-seek", "yes");
        ApplyExtractWindow(core, startSec, durationSec, IsRemote(mediaPath));

        core.Initialize();
        ApplyHttpHeadersAfterInit(core, httpHeaders);
        if (!core.TryCommand("loadfile", mediaPath, "replace"))
            throw new InvalidOperationException("libmpv loadfile failed");

        var expectedBytes = ExpectedPcmWavBytes(durationSec);
        // speed=100: finish well under realtime; still allow demux stalls.
        var maxIters = durationSec > 0
            ? Math.Clamp((int)(durationSec * 8) + 100, 120, 1200)
            : 2400;
        WaitUntilDone(core, wavPath, minBytes: 1024, maxIters: maxIters, ct, expectedBytes);
        try { core.Command("quit"); } catch { /* ignore */ }
        WaitForStableSize(wavPath, minBytes: 1024, maxMs: 800, ct);
    }

    private static void ApplyExtractWindow(
        LibmpvCore core, double startSec, double durationSec, bool remote)
    {
        if (remote)
            core.SetOption("demuxer-readahead-secs", "8");
        if (startSec > 0.05)
            core.SetOption("start", startSec.ToString("0.###", CultureInfo.InvariantCulture));
        if (durationSec > 0)
            core.SetOption("length", durationSec.ToString("0.###", CultureInfo.InvariantCulture));
    }

    private static long ExpectedPcmWavBytes(double durationSec)
        => durationSec > 0
            ? 44L + (long)Math.Ceiling(16_000 * durationSec) * 2
            : 0;

    private static void TryDeleteQuiet(string path)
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
        CancellationToken ct,
        long expectedBytes = 0)
    {
        long lastSize = -1;
        var stable = 0;
        var endFile = false;
        core.OnEof = () => endFile = true;
        var info = new FileInfo(outputPath);
        try
        {
            for (var i = 0; i < maxIters; i++)
            {
                ct.ThrowIfCancellationRequested();
                core.DrainEvents();
                if (!core.IsAlive) return;

                // eof-reached often stays false for short --length PCM; end-file still fires for encode/remux.
                var eof = endFile || core.GetFlag("eof-reached") == true;
                info.Refresh();
                if (info.Exists)
                {
                    var size = info.Length;
                    if (size >= minBytes)
                    {
                        if (size == lastSize) stable++;
                        else { stable = 0; lastSize = size; }

                        if (expectedBytes > 0)
                        {
                            // Header / resampler can land a few percent under the nominal PCM size.
                            if (size >= (long)(expectedBytes * 0.97) && stable >= 2)
                                return;
                            if (eof && stable >= 2)
                                return;
                            // A 300ms disk pause mid-window used to commit a truncated WAV.
                            // Only a long stall near the target counts as finished.
                            if (stable >= 24 && size >= (long)(expectedBytes * 0.90))
                                return;
                        }
                        else if (eof && stable >= 2)
                        {
                            // Clip encode / remux: do not finish on a size stall. x264 writes in bursts.
                            return;
                        }
                    }
                }

                Thread.Sleep(50);
            }
        }
        finally
        {
            core.OnEof = null;
        }

        // Timed out. A short stub must not be transcribed as a full window.
        // Early eof / target-size returns above skip this check, so a real short tail still succeeds.
        if (expectedBytes > 0)
        {
            info.Refresh();
            var size = info.Exists ? info.Length : 0;
            if (size < (long)(expectedBytes * 0.50))
                throw new InvalidOperationException("wav_extract_incomplete");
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
