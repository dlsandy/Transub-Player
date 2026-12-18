using System.Globalization;
using System.Text.RegularExpressions;
using TransubPlayer.Core.Libmpv;

namespace TransubPlayer.Engine.Runtime;

/// <summary>
/// Headless media helpers: Windows uses in-process <c>libmpv-2.dll</c>;
/// macOS keeps the Homebrew / PATH <c>mpv</c> CLI when the DLL is absent.
/// </summary>
internal static class EngineMpv
{
    private static readonly Regex DurationMarker = new(
        @"^DURATION:([0-9]+(?:\.[0-9]+)?)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string? FindLibmpv()
    {
        foreach (var c in LibMpvNative.Candidates())
        {
            if (File.Exists(c))
                return Path.GetFullPath(c);
        }
        return null;
    }

    public static string? FindBinary()
    {
        var dll = FindLibmpv();
        if (dll is not null)
            return dll;

        var candidates = new List<string>();
        var cwd = Directory.GetCurrentDirectory();
        candidates.Add(Path.Combine(cwd, "mpv"));
        candidates.Add(Path.Combine(cwd, "mpv", "mpv"));
        candidates.Add("/opt/homebrew/bin/mpv");
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            candidates.Add(Path.Combine(dir, "mpv"));

        var dirInfo = new DirectoryInfo(cwd);
        for (var i = 0; i < 8 && dirInfo is not null; i++, dirInfo = dirInfo.Parent)
            candidates.Add(Path.Combine(dirInfo.FullName, "native", "mpv", "mpv"));

        foreach (var c in candidates.Distinct(StringComparer.Ordinal))
        {
            if (File.Exists(c))
                return c;
        }

        return null;
    }

    public static async Task<double> ProbeDurationAsync(string mediaPath, CancellationToken ct)
    {
        var dll = FindLibmpv();
        if (dll is not null)
        {
            var sec = await LibmpvHeadless.ProbeDurationAsync(mediaPath, dll, null, ct).ConfigureAwait(false);
            if (sec is > 0) return sec.Value;
            throw new InvalidOperationException("duration_probe_failed");
        }

        var mpv = FindBinary() ?? throw new InvalidOperationException("mpv_missing");
        var psi = BasePsi(mpv);
        psi.ArgumentList.Add("--vo=null");
        psi.ArgumentList.Add("--ao=null");
        psi.ArgumentList.Add("--frames=1");
        psi.ArgumentList.Add("--quiet");
        psi.ArgumentList.Add("--terminal=yes");
        psi.ArgumentList.Add("--term-playing-msg=DURATION:${=duration}");
        if (mediaPath.Contains("://", StringComparison.Ordinal))
            psi.ArgumentList.Add("--network-timeout=30");
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(mediaPath);

        var (_, stdout, stderr) = await RunAsync(psi, ct, readStdout: true).ConfigureAwait(false);
        if (TryParseDuration(stdout, out var d) || TryParseDuration(stderr, out d))
            return d;
        throw new InvalidOperationException("duration_probe_failed");
    }

    public static async Task<string> ExtractWavAsync(
        string mediaPath,
        double startSec,
        double durationSec,
        CancellationToken ct)
    {
        var wav = Path.Combine(Path.GetTempPath(), "transub-asr-" + Guid.NewGuid().ToString("N") + ".wav");
        var dll = FindLibmpv();
        if (dll is not null)
        {
            try
            {
                await LibmpvHeadless.ExtractWavAsync(mediaPath, wav, startSec, durationSec, dll, null, ct)
                    .ConfigureAwait(false);
                return wav;
            }
            catch
            {
                TryDelete(wav);
                throw;
            }
        }

        var mpv = FindBinary() ?? throw new InvalidOperationException("mpv_missing");
        var psi = BasePsi(mpv);
        psi.ArgumentList.Add("--really-quiet");
        psi.ArgumentList.Add("--no-video");
        psi.ArgumentList.Add("--vo=null");
        psi.ArgumentList.Add("--ao=pcm");
        psi.ArgumentList.Add($"--ao-pcm-file={wav}");
        psi.ArgumentList.Add("--ao-pcm-waveheader=yes");
        psi.ArgumentList.Add("--af=aresample=16000,format=s16");
        psi.ArgumentList.Add("--audio-channels=mono");
        if (mediaPath.Contains("://", StringComparison.Ordinal))
        {
            psi.ArgumentList.Add("--network-timeout=30");
            psi.ArgumentList.Add("--demuxer-readahead-secs=20");
        }
        if (startSec > 0.05)
            psi.ArgumentList.Add($"--start={startSec.ToString("0.###", CultureInfo.InvariantCulture)}");
        if (durationSec > 0)
            psi.ArgumentList.Add($"--length={durationSec.ToString("0.###", CultureInfo.InvariantCulture)}");
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(mediaPath);

        try
        {
            // Always drain stdout — an unread redirected pipe can deadlock WaitForExitAsync.
            var (code, _, err) = await RunAsync(psi, ct, readStdout: true).ConfigureAwait(false);
            if (code != 0 || !File.Exists(wav) || new FileInfo(wav).Length < 1024)
            {
                TryDelete(wav);
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? "wav_extract_failed" : err.Trim());
            }
            return wav;
        }
        catch
        {
            TryDelete(wav);
            throw;
        }
    }

    public static void TryDelete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }

    private static System.Diagnostics.ProcessStartInfo BasePsi(string mpv)
        => new()
        {
            FileName = mpv,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

    private static bool TryParseDuration(string text, out double sec)
    {
        sec = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = DurationMarker.Match(line);
            if (!m.Success) continue;
            if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out sec) && sec > 0)
                return true;
        }
        return false;
    }

    private static async Task<(int Code, string Stdout, string Stderr)> RunAsync(
        System.Diagnostics.ProcessStartInfo psi,
        CancellationToken ct,
        bool readStdout)
    {
        psi.ArgumentList.Insert(0, "--no-config");
        using var proc = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException("mpv_start_failed");
        await using var reg = ct.Register(() =>
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
        });

        // Always drain stdout — leaving the pipe unread can deadlock WaitForExitAsync.
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (proc.ExitCode, readStdout ? stdout : "", stderr);
    }
}
