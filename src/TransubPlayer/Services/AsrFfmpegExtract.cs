using System.Diagnostics;
using System.Globalization;

namespace TransubPlayer.Services;

/// <summary>
/// Windowed 16 kHz mono WAV extract via ffmpeg CLI (separate process).
/// Avoids a second in-process libmpv demux of the file the player is reading.
/// </summary>
internal static class AsrFfmpegExtract
{
    public static bool IsAvailable()
        => !string.IsNullOrWhiteSpace(StreamRecord.FindFfmpeg());

    /// <summary>
    /// Local files without custom HTTP headers can use ffmpeg.
    /// Remote / headered URLs stay on libmpv (cookie / referer).
    /// </summary>
    public static bool CanExtract(
        string mediaPath,
        IReadOnlyDictionary<string, string>? httpHeaders)
    {
        if (httpHeaders is { Count: > 0 })
            return false;
        if (string.IsNullOrWhiteSpace(mediaPath))
            return false;
        if (MediaSourceHelper.IsNonLocalMedia(mediaPath))
            return false;
        try
        {
            return File.Exists(mediaPath);
        }
        catch
        {
            return false;
        }
    }

    public static async Task ExtractWavAsync(
        string mediaPath,
        string wavPath,
        double startSec,
        double durationSec,
        CancellationToken ct)
    {
        var ffmpeg = StreamRecord.FindFfmpeg()
            ?? throw new InvalidOperationException("ffmpeg_missing");

        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            WorkingDirectory = Path.GetDirectoryName(ffmpeg) ?? AppContext.BaseDirectory,
        };
        // -ss before -i: input seek (fast). Fine for ASR; sample-accurate not required.
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-y");
        if (startSec > 0.02)
        {
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(startSec.ToString("0.###", CultureInfo.InvariantCulture));
        }

        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add(Math.Max(0.05, durationSec).ToString("0.###", CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(mediaPath);
        psi.ArgumentList.Add("-vn");
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add("0:a:0?");
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add("16000");
        psi.ArgumentList.Add("-c:a");
        psi.ArgumentList.Add("pcm_s16le");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("wav");
        psi.ArgumentList.Add(wavPath);

        var (code, err) = await RunAsync(psi, ct).ConfigureAwait(false);
        if (code != 0 || !File.Exists(wavPath) || new FileInfo(wavPath).Length < 1024)
        {
            var tip = string.IsNullOrWhiteSpace(err) ? "ffmpeg_extract_failed" : err.Trim();
            if (tip.Length > 240) tip = tip[^240..];
            throw new InvalidOperationException(tip);
        }
    }

    private static async Task<(int ExitCode, string Stderr)> RunAsync(
        ProcessStartInfo psi,
        CancellationToken ct)
    {
        Process? proc = null;
        try
        {
            proc = Process.Start(psi)
                ?? throw new InvalidOperationException("ffmpeg_start_failed");
            try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch { /* ignore */ }
            ChildProcessLifetime.Track(proc);

            using var killReg = ct.Register(static state =>
            {
                try
                {
                    var p = (Process)state!;
                    if (!p.HasExited)
                        p.Kill(entireProcessTree: true);
                }
                catch
                {
                    // already gone
                }
            }, proc);

            var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                }
                catch { /* ignore */ }

                throw;
            }

            var err = await stderrTask.ConfigureAwait(false);
            return (proc.ExitCode, err ?? "");
        }
        finally
        {
            try { proc?.Dispose(); } catch { /* ignore */ }
        }
    }
}
