using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TransubPlayer.Services;

/// <summary>
/// One-time audio-only copy of a local media file so ASR never demuxes the playing path.
/// Prefers ffmpeg stream-copy into cache; falls back to null (caller keeps original path).
/// </summary>
internal static class AsrAudioSidecar
{
    private static readonly object Gate = new();
    private static string? _lastSource;
    private static string? _lastSidecar;
    private static Task<string?>? _inflight;

    /// <summary>Existing sidecar on disk, or null (no remux). Safe to call on the hot path.</summary>
    public static string? TryGetCached(
        string mediaPath,
        IReadOnlyDictionary<string, string>? httpHeaders = null)
    {
        if (!TryResolveDest(mediaPath, httpHeaders, out _, out var dest))
            return null;
        try
        {
            if (File.Exists(dest) && new FileInfo(dest).Length > 1024)
                return dest;
        }
        catch
        {
            // ignore
        }

        return null;
    }

    /// <summary>
    /// Returns a cached/local audio sidecar path, or null when unavailable (remote / no ffmpeg / failure).
    /// </summary>
    public static async Task<string?> EnsureAsync(
        string mediaPath,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? httpHeaders = null)
    {
        if (!TryResolveDest(mediaPath, httpHeaders, out _, out var dest))
            return null;

        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

        if (File.Exists(dest) && new FileInfo(dest).Length > 1024)
        {
            PlayerLog.WriteEngine("ASR audio sidecar · cache hit");
            return dest;
        }

        Task<string?> work;
        lock (Gate)
        {
            if (_inflight is not null
                && string.Equals(_lastSource, mediaPath, StringComparison.OrdinalIgnoreCase)
                && !_inflight.IsCompleted)
            {
                work = _inflight;
            }
            else if (_lastSidecar is not null
                     && string.Equals(_lastSource, mediaPath, StringComparison.OrdinalIgnoreCase)
                     && File.Exists(_lastSidecar))
            {
                return _lastSidecar;
            }
            else
            {
                work = BuildSidecarAsync(mediaPath, dest, ct);
                _inflight = work;
                _lastSource = mediaPath;
            }
        }

        var path = await work.ConfigureAwait(false);
        lock (Gate)
        {
            if (ReferenceEquals(_inflight, work))
                _inflight = null;
            if (path is not null)
            {
                _lastSource = mediaPath;
                _lastSidecar = path;
            }
        }

        return path;
    }

    private static async Task<string?> BuildSidecarAsync(
        string mediaPath,
        string dest,
        CancellationToken ct)
    {
        var ffmpeg = StreamRecord.FindFfmpeg();
        if (ffmpeg is null) return null;

        var tmp = dest + ".partial";
        try
        {
            TryDelete(tmp);
            TryDelete(dest);

            var sw = Stopwatch.StartNew();
            // Cap wait so a stuck remux cannot delay the first cue forever.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));
            var buildCt = timeoutCts.Token;

            // Caller starts this only when ASR already leads the playhead. Do not take the extract
            // gate — a 90s PCM refill must not wait behind a full-track remux.
            // Stream-copy audio only — usually seconds even for long films.
            if (!await TryRunCopyAsync(ffmpeg, mediaPath, tmp, reencode: false, buildCt).ConfigureAwait(false))
            {
                TryDelete(tmp);
                if (!await TryRunCopyAsync(ffmpeg, mediaPath, tmp, reencode: true, buildCt).ConfigureAwait(false))
                {
                    PlayerLog.WriteEngine("ASR audio sidecar · failed (copy + reencode)");
                    TryDelete(tmp);
                    return null;
                }
            }

            if (!File.Exists(tmp) || new FileInfo(tmp).Length < 1024)
            {
                TryDelete(tmp);
                return null;
            }

            File.Move(tmp, dest, overwrite: true);
            PlayerLog.WriteEngine(
                $"ASR audio sidecar · ready {sw.ElapsedMilliseconds}ms · {new FileInfo(dest).Length} bytes");
            return dest;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryDelete(tmp);
            PlayerLog.WriteEngine("ASR audio sidecar · timed out — window extract will use media path via ffmpeg");
            return null;
        }
        catch (OperationCanceledException)
        {
            TryDelete(tmp);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(tmp);
            PlayerLog.WriteEngine("ASR audio sidecar · " + ex.Message);
            return null;
        }
    }

    private static async Task<bool> TryRunCopyAsync(
        string ffmpeg,
        string mediaPath,
        string outputPath,
        bool reencode,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(ffmpeg) ?? AppContext.BaseDirectory,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(mediaPath);
        psi.ArgumentList.Add("-vn");
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add("0:a:0?");
        if (reencode)
        {
            psi.ArgumentList.Add("-c:a");
            psi.ArgumentList.Add("aac");
            psi.ArgumentList.Add("-b:a");
            psi.ArgumentList.Add("128k");
        }
        else
        {
            psi.ArgumentList.Add("-c:a");
            psi.ArgumentList.Add("copy");
        }

        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("matroska");
        psi.ArgumentList.Add(outputPath);

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc is null) return false;
            // Idle — full-track remux must not steal disk from the playing demuxer.
            try { proc.PriorityClass = ProcessPriorityClass.Idle; }
            catch
            {
                try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; }
                catch { /* ignore */ }
            }
            ChildProcessLifetime.Track(proc);

            using var killReg = ct.Register(static state =>
            {
                try
                {
                    var p = (Process)state!;
                    if (!p.HasExited)
                        p.Kill(entireProcessTree: true);
                }
                catch { /* ignore */ }
            }, proc);

            var errTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            _ = await errTask.ConfigureAwait(false);
            return proc.ExitCode == 0
                   && File.Exists(outputPath)
                   && new FileInfo(outputPath).Length > 1024;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return false;
        }
        finally
        {
            try { proc?.Dispose(); } catch { /* ignore */ }
        }
    }

    private static bool TryResolveDest(
        string mediaPath,
        IReadOnlyDictionary<string, string>? httpHeaders,
        out FileInfo info,
        out string dest)
    {
        info = null!;
        dest = "";
        if (!AsrFfmpegExtract.CanExtract(mediaPath, httpHeaders))
            return false;
        if (!AsrFfmpegExtract.IsAvailable())
            return false;
        try
        {
            info = new FileInfo(mediaPath);
            if (!info.Exists || info.Length <= 0)
                return false;
        }
        catch
        {
            return false;
        }

        dest = Path.Combine(AppPaths.CacheDir, "asr-sidecar", BuildKey(info) + ".mka");
        return true;
    }

    private static string BuildKey(FileInfo info)
    {
        var raw = string.Join('|',
            info.FullName.ToLowerInvariant(),
            info.Length.ToString(CultureInfo.InvariantCulture),
            info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash.AsSpan(0, 10)).ToLowerInvariant();
    }

    private static void TryDelete(string path)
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
}
