using System.Diagnostics;
using System.Globalization;
using System.Text;
using TransubPlayer.Core.Engines;
using TransubPlayer.Localization;

namespace TransubPlayer.Services;

/// <summary>
/// Rolling-window ASR for open-ended streams / screen capture.
/// Advances a monotonic cursor (no thrashing re-recognition of the same span).
/// Bounded cue memory; writes <c>live.source.srt</c> under the preview output dir.
/// </summary>
internal sealed class LiveAsrSession : ILiveAsrSession
{
    private readonly AsrPipeline _engine;
    private readonly AppSettings _settings;
    private readonly Action<string> _status;
    private readonly Action<string> _log;
    private readonly Func<double>? _getPlayheadSec;
    private readonly Action<string>? _onSourceUpdated;
    private readonly object _gate = new();
    private CancellationTokenSource? _runCts;
    private Task? _loop;
    private int _disposed;
    private double _tip;
    private int _failStreak;

    public bool IsRunning
    {
        get
        {
            var t = _loop;
            return t is { IsCompleted: false };
        }
    }

    public double TipSeconds
    {
        get { lock (_gate) return _tip; }
    }

    public string? SourceSrtPath { get; private set; }

    public LiveAsrSession(
        AsrPipeline engine,
        AppSettings settings,
        Action<string> status,
        Action<string> log,
        Func<double>? getPlayheadSec = null,
        Action<string>? onSourceUpdated = null)
    {
        _engine = engine;
        _settings = settings;
        _status = status;
        _log = log;
        _getPlayheadSec = getPlayheadSec;
        _onSourceUpdated = onSourceUpdated;
    }

    public async Task StartAsync(LiveAsrStartRequest request, CancellationToken ct)
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);

        var opts = request.Options ?? LiveAsrOptions.Default;
        Directory.CreateDirectory(request.OutputDirectory);
        var srtPath = Path.Combine(request.OutputDirectory, "live.source.srt");
        SourceSrtPath = srtPath;
        await File.WriteAllTextAsync(srtPath, "", Encoding.UTF8, ct).ConfigureAwait(false);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _runCts = cts;
        _failStreak = 0;
        _loop = Task.Run(() => RunLoopAsync(request, opts, srtPath, cts.Token), CancellationToken.None);
        _status(Loc.Get("Main.Status.LiveAsrRunning"));
        _log("LiveAsrSession started");
    }

    public async Task StopAsync(CancellationToken ct)
    {
        var cts = Interlocked.Exchange(ref _runCts, null);
        var loop = Interlocked.Exchange(ref _loop, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
        }

        if (loop is not null)
        {
            try { await loop.WaitAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        try { await _engine.CancelJobAsync(CancellationToken.None).ConfigureAwait(false); }
        catch { /* ignore */ }

        cts?.Dispose();
    }

    private async Task RunLoopAsync(
        LiveAsrStartRequest request,
        LiveAsrOptions opts,
        string srtPath,
        CancellationToken ct)
    {
        await _engine.EnsureReadyAsync(ct).ConfigureAwait(false);

        var cues = new List<Cue>();
        var extractPath = string.IsNullOrWhiteSpace(request.ExtractMediaPath)
            ? request.MediaPath
            : request.ExtractMediaPath!;

        // Monotonic media cursor — never re-cover the same span (perf + stability).
        var cursor = 0.0;
        var window = Math.Clamp(opts.WindowSec, 6, 24);
        var overlap = Math.Clamp(opts.OverlapSec, 0.5, 3);
        var sliceDir = Path.Combine(Path.GetTempPath(), "transub-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sliceDir);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Prefer player clock when available (live HLS position); else grow from cursor.
                var playhead = 0.0;
                try { playhead = Math.Max(0, _getPlayheadSec?.Invoke() ?? 0); }
                catch { /* ignore */ }

                if (playhead > cursor + 1)
                    cursor = Math.Max(cursor, playhead - window);

                // Wait until we have enough fresh audio ahead of the cursor.
                if (playhead > 0 && playhead < cursor + Math.Max(4, window * 0.5))
                {
                    await Task.Delay(400, ct).ConfigureAwait(false);
                    continue;
                }

                if (_engine.HasActiveJob)
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                    continue;
                }

                var start = Math.Max(0, cursor);
                var len = window;
                _status(Loc.Format("Main.Status.LiveAsrWindow", MediaTimeFormat.Format(start)));

                var sw = Stopwatch.StartNew();
                try
                {
                    foreach (var stale in Directory.EnumerateFiles(sliceDir, "*.*"))
                    {
                        try { File.Delete(stale); } catch { /* ignore */ }
                    }

                    var job = new AsrJobRequest(
                        MediaPath: extractPath,
                        OutputDir: sliceDir,
                        Language: request.Language,
                        AsrModel: ModelPicker.Normalize(_settings.AsrModel),
                        ContentProfile: "live",
                        StartFromSeconds: start,
                        KnownDurationSec: start + len,
                        ExtractMediaPath: extractPath,
                        HttpHeaders: request.HttpHeaders,
                        AlignRestart: false);

                    var ok = await _engine.RunJobAndWaitAsync(job, ct).ConfigureAwait(false);
                    if (!ok)
                    {
                        _failStreak++;
                        await BackoffAsync(ct).ConfigureAwait(false);
                        continue;
                    }

                    var produced = Directory.EnumerateFiles(sliceDir, "*.srt")
                        .Select(f => new FileInfo(f))
                        .Where(f => f.Exists && f.Length > 8)
                        .OrderByDescending(f => f.Length)
                        .Select(f => f.FullName)
                        .FirstOrDefault();

                    if (produced is null)
                    {
                        _failStreak++;
                        // Still advance so we do not spin on a silent/broken window.
                        cursor = start + Math.Max(2, len - overlap);
                        await BackoffAsync(ct).ConfigureAwait(false);
                        continue;
                    }

                    var sliceCues = SubtitleFile.ParseSrt(produced);
                    MergeLiveCues(cues, sliceCues, opts);
                    await WriteSrtAsync(srtPath, cues, ct).ConfigureAwait(false);
                    try { _onSourceUpdated?.Invoke(srtPath); }
                    catch (Exception ex) { _log("LiveAsr UI update: " + ex.Message); }

                    cursor = start + Math.Max(2, len - overlap);
                    lock (_gate) _tip = Math.Max(_tip, cues.Count > 0 ? cues[^1].End : cursor);
                    _failStreak = 0;

                    // Pace: don't start the next window faster than recognition took (GPU relief).
                    var spent = sw.Elapsed;
                    var minGap = TimeSpan.FromSeconds(Math.Clamp(len * 0.35, 2, 10));
                    if (spent < minGap)
                        await Task.Delay(minGap - spent, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _failStreak++;
                    _log("LiveAsr window failed: " + ex.Message);
                    await BackoffAsync(ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // normal stop
        }
        finally
        {
            try { Directory.Delete(sliceDir, recursive: true); } catch { /* ignore */ }
            _log($"LiveAsrSession stopped · cues={cues.Count.ToString(CultureInfo.InvariantCulture)} · tip={_tip:0.#}s");
        }
    }

    private async Task BackoffAsync(CancellationToken ct)
    {
        var sec = Math.Min(12, 1.5 * Math.Pow(1.6, Math.Min(_failStreak, 6)));
        await Task.Delay(TimeSpan.FromSeconds(sec), ct).ConfigureAwait(false);
    }

    private static void MergeLiveCues(List<Cue> dest, IReadOnlyList<Cue> incoming, LiveAsrOptions opts)
    {
        foreach (var c in incoming)
        {
            if (string.IsNullOrWhiteSpace(c.Text)) continue;
            if (dest.Count > 0)
            {
                var last = dest[^1];
                if (Math.Abs(last.Start - c.Start) < 0.35
                    && string.Equals(last.Text, c.Text, StringComparison.Ordinal))
                    continue;
                // Drop cues that jump backward hard (stale window).
                if (c.End < last.Start - 1.0)
                    continue;
            }

            dest.Add(c);
        }

        if (dest.Count > 1)
            dest.Sort(static (a, b) => a.Start.CompareTo(b.Start));

        if (dest.Count > opts.MaxCues)
            dest.RemoveRange(0, dest.Count - opts.MaxCues);

        if (dest.Count > 0 && opts.RetainBehindSec > 0)
        {
            var tip = dest[^1].End;
            var minStart = tip - opts.RetainBehindSec;
            dest.RemoveAll(c => c.End < minStart);
        }
    }

    private static async Task WriteSrtAsync(string path, List<Cue> cues, CancellationToken ct)
    {
        var sb = new StringBuilder(cues.Count * 64);
        var i = 1;
        foreach (var c in cues)
        {
            sb.Append(i++).Append('\n');
            sb.Append(FormatTs(c.Start)).Append(" --> ").Append(FormatTs(c.End)).Append('\n');
            sb.Append(c.Text.Trim()).Append("\n\n");
        }

        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, sb.ToString(), Encoding.UTF8, ct).ConfigureAwait(false);
        File.Copy(tmp, path, overwrite: true);
        try { File.Delete(tmp); } catch { /* ignore */ }
    }

    private static string FormatTs(double sec)
    {
        if (sec < 0) sec = 0;
        var t = TimeSpan.FromSeconds(sec);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
