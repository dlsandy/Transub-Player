using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TransubPlayer.Services;

/// <summary>
/// Samples a few downscaled frames via ffmpeg and aggregates <see cref="SceneToneMetrics"/>.
/// Skips non-local media / missing ffmpeg (caller then uses preference baseline).
/// </summary>
internal static class SceneToneSampler
{
    private const int FrameWidth = 128;
    private const int SampleCount = 4;
    private const int MaxConsecutiveGrabFails = 2;

    public static async Task<SceneToneMetrics?> SampleAsync(
        string mediaPath,
        CancellationToken ct,
        double durationHintSec = 0)
    {
        if (string.IsNullOrWhiteSpace(mediaPath)
            || MediaSourceHelper.IsNonLocalMedia(mediaPath)
            || !File.Exists(mediaPath))
            return null;

        var ffmpeg = StreamRecord.FindFfmpeg();
        if (string.IsNullOrWhiteSpace(ffmpeg))
            return null;

        var duration = durationHintSec > 1.0
            ? durationHintSec
            : await ProbeDurationAsync(ffmpeg, mediaPath, ct).ConfigureAwait(false);

        var knownDuration = duration > 1.0;
        if (!knownDuration)
            duration = 0;

        var tempDir = Path.Combine(AppPaths.CacheDir, "scene-tone");
        Directory.CreateDirectory(tempDir);

        var times = BuildSampleTimes(duration, knownDuration);
        var accumulated = new List<SceneToneMetrics>(times.Length);
        var consecutiveFails = 0;

        try
        {
            for (var i = 0; i < times.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var outFile = Path.Combine(tempDir, $"st-{Environment.ProcessId}-{i}-{Guid.NewGuid():N}.jpg");
                try
                {
                    var ok = await GrabFrameAsync(ffmpeg, mediaPath, times[i], outFile, ct)
                        .ConfigureAwait(false);
                    if (!ok || !File.Exists(outFile))
                    {
                        consecutiveFails++;
                        if (!knownDuration && consecutiveFails >= MaxConsecutiveGrabFails)
                            break;
                        continue;
                    }

                    consecutiveFails = 0;
                    var metrics = AnalyzeImageFile(outFile);
                    if (metrics is not null)
                        accumulated.Add(metrics);
                }
                finally
                {
                    try { if (File.Exists(outFile)) File.Delete(outFile); } catch { /* ignore */ }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return accumulated.Count > 0 ? Average(accumulated) : null;
        }

        return accumulated.Count > 0 ? Average(accumulated) : null;
    }

    private static double[] BuildSampleTimes(double duration, bool knownDuration)
    {
        if (!knownDuration)
        {
            // Unknown length: short absolute seeks — avoid wasting six seeks into EOF.
            return [1.0, 3.0, 8.0, 15.0];
        }

        var margin = Math.Max(0.4, duration * 0.08);
        var span = Math.Max(0.4, duration - margin * 2);
        var times = new double[SampleCount];
        for (var i = 0; i < SampleCount; i++)
            times[i] = margin + span * ((i + 0.5) / SampleCount);
        return times;
    }

    private static async Task<double> ProbeDurationAsync(string ffmpeg, string mediaPath, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(ffmpeg) ?? "";
        var ffprobe = Path.Combine(dir, "ffprobe.exe");
        if (!File.Exists(ffprobe))
            return 0;

        var psi = new ProcessStartInfo
        {
            FileName = ffprobe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-show_entries");
        psi.ArgumentList.Add("format=duration");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
        psi.ArgumentList.Add(mediaPath);

        using var proc = new Process { StartInfo = psi };
        try
        {
            if (!proc.Start())
                return 0;
            ChildProcessLifetime.Track(proc);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            if (proc.ExitCode != 0)
                return 0;
            var line = (stdout ?? "").Trim();
            return double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && sec > 0
                ? sec
                : 0;
        }
        catch (OperationCanceledException)
        {
            TryKill(proc);
            throw;
        }
        catch
        {
            TryKill(proc);
            return 0;
        }
    }

    private static async Task<bool> GrabFrameAsync(
        string ffmpeg,
        string mediaPath,
        double seconds,
        string outFile,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(seconds.ToString("0.###", CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(mediaPath);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"scale={FrameWidth}:-2");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("8");
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add(outFile);

        using var proc = new Process { StartInfo = psi };
        try
        {
            if (!proc.Start())
                return false;
            ChildProcessLifetime.Track(proc);
            // Drain pipes so a chatty ffmpeg cannot deadlock on a full stderr buffer.
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            _ = await stdoutTask.ConfigureAwait(false);
            return proc.ExitCode == 0 && File.Exists(outFile);
        }
        catch (OperationCanceledException)
        {
            TryKill(proc);
            throw;
        }
        catch
        {
            TryKill(proc);
            return false;
        }
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch { /* ignore */ }
    }

    /// <summary>Analyze a still image (jpg/png) produced by ffmpeg or mpv screenshot.</summary>
    public static SceneToneMetrics? AnalyzeImageFile(string path)
    {
        try
        {
            BitmapSource source;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var decoder = BitmapDecoder.Create(
                    fs,
                    BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);
                source = decoder.Frames[0];
                source.Freeze();
            }

            if (source.Format != PixelFormats.Bgra32)
            {
                var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                converted.Freeze();
                source = converted;
            }

            var w = source.PixelWidth;
            var h = source.PixelHeight;
            if (w < 8 || h < 8)
                return null;

            // Downscale huge frames (live screenshot) before CopyPixels — avoid ~33MB 4K buffers.
            const int analyzeMax = 256;
            if (w > analyzeMax || h > analyzeMax)
            {
                var scale = Math.Min(analyzeMax / (double)w, analyzeMax / (double)h);
                var tw = Math.Max(8, (int)Math.Round(w * scale));
                var th = Math.Max(8, (int)Math.Round(h * scale));
                var scaled = new TransformedBitmap(source, new ScaleTransform(tw / (double)w, th / (double)h));
                scaled.Freeze();
                source = scaled;
                w = source.PixelWidth;
                h = source.PixelHeight;
            }

            // Analyze a sparse grid instead of every pixel (enough for global tone stats).
            const int step = 2;
            var stride = w * 4;
            var pixels = new byte[stride * h];
            source.CopyPixels(pixels, stride, 0);

            var capacity = ((w + step - 1) / step) * ((h + step - 1) / step);
            var L = new float[capacity];
            var count = 0;
            double sumL = 0, sumWarm = 0, sumChroma = 0;
            var neutralWarm = 0.0;
            var neutralCount = 0;
            var shadowClip = 0;
            var highlightClip = 0;

            for (var y = 0; y < h; y += step)
            {
                var row = y * stride;
                for (var x = 0; x < w; x += step)
                {
                    var o = row + x * 4;
                    var b = pixels[o] / 255.0;
                    var g = pixels[o + 1] / 255.0;
                    var r = pixels[o + 2] / 255.0;
                    var lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) * 100.0;
                    L[count++] = (float)lum;
                    sumL += lum;
                    if (lum < 5) shadowClip++;
                    if (lum > 95) highlightClip++;

                    var warm = (r - b) * 50.0;
                    var tint = (g - (r + b) * 0.5) * 50.0;
                    var chroma = Math.Sqrt(warm * warm + tint * tint);
                    sumWarm += warm;
                    sumChroma += chroma;
                    if (chroma < 12 && lum is > 15 and < 88)
                    {
                        neutralWarm += warm;
                        neutralCount++;
                    }
                }
            }

            if (count < 16)
                return null;

            var meanL = sumL / count;
            double varSum = 0;
            for (var i = 0; i < count; i++)
            {
                var d = L[i] - meanL;
                varSum += d * d;
            }

            var stdL = Math.Sqrt(varSum / count);
            var castWarm = neutralCount > count * 0.01
                ? neutralWarm / neutralCount
                : sumWarm / count * 0.25;

            // Sparse Laplacian on the spatial luma grid — must run before sorting L.
            var gw = (w + step - 1) / step;
            var gh = (h + step - 1) / step;
            double lapAcc = 0;
            var lapCount = 0;
            for (var gy = 1; gy < gh - 1; gy++)
            {
                for (var gx = 1; gx < gw - 1; gx++)
                {
                    var idx = gy * gw + gx;
                    if (idx >= count) continue;
                    var c = L[idx];
                    var up = L[(gy - 1) * gw + gx];
                    var dn = L[(gy + 1) * gw + gx];
                    var lf = L[gy * gw + (gx - 1)];
                    var rt = L[gy * gw + (gx + 1)];
                    var lap = up + dn + lf + rt - 4 * c;
                    lapAcc += lap * lap;
                    lapCount++;
                }
            }

            Array.Sort(L, 0, count);
            var medianL = L[count / 2];
            var p5 = L[Math.Clamp((int)(count * 0.05), 0, count - 1)];
            var p95 = L[Math.Clamp((int)(count * 0.95), 0, count - 1)];

            return new SceneToneMetrics
            {
                MeanL = meanL,
                MedianL = medianL,
                StdL = stdL,
                P5L = p5,
                P95L = p95,
                ShadowClip = shadowClip / (double)count,
                HighlightClip = highlightClip / (double)count,
                MeanChroma = sumChroma / count,
                WarmthCast = castWarm,
                SharpnessVar = lapCount > 0 ? lapAcc / lapCount : 300,
            };
        }
        catch
        {
            return null;
        }
    }

    private static SceneToneMetrics Average(IReadOnlyList<SceneToneMetrics> list)
    {
        double Mean(Func<SceneToneMetrics, double> sel) => list.Average(sel);
        return new SceneToneMetrics
        {
            MeanL = Mean(m => m.MeanL),
            MedianL = Mean(m => m.MedianL),
            StdL = Mean(m => m.StdL),
            P5L = Mean(m => m.P5L),
            P95L = Mean(m => m.P95L),
            ShadowClip = Mean(m => m.ShadowClip),
            HighlightClip = Mean(m => m.HighlightClip),
            MeanChroma = Mean(m => m.MeanChroma),
            WarmthCast = Mean(m => m.WarmthCast),
            SharpnessVar = Mean(m => m.SharpnessVar),
        };
    }
}
