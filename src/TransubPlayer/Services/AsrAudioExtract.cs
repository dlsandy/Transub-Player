using System.Globalization;
using TransubPlayer.Core.Libmpv;
using TransubPlayer.Localization;

namespace TransubPlayer.Services;

/// <summary>Extract 16 kHz mono PCM WAV via in-process libmpv (no bundled ffmpeg / mpv.exe).</summary>
internal static class AsrAudioExtract
{
    /// <summary>Sentinel when duration probe fails (libmpv unavailable / no duration).</summary>
    internal const double FallbackDurationSec = 3600;

    internal static bool IsFallbackDuration(double sec)
        => Math.Abs(sec - FallbackDurationSec) < 0.5;

    public static async Task<double> ProbeDurationAsync(
        string mediaPath,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? httpHeaders = null)
    {
        var dll = MpvLocator.Find()
            ?? throw new InvalidOperationException(Loc.Get("Main.Status.MpvMissing"));

        try
        {
            var sec = await LibmpvHeadless.ProbeDurationAsync(mediaPath, dll, httpHeaders, ct)
                .ConfigureAwait(false);
            if (sec is > 0)
            {
                PlayerLog.WriteEngine($"ASR media duration={sec.Value.ToString("0.###", CultureInfo.InvariantCulture)}s");
                return sec.Value;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            PlayerLog.WriteEngine($"ASR duration probe failed; assuming {FallbackDurationSec:0}s · {ex.Message}");
            return FallbackDurationSec;
        }

        PlayerLog.WriteEngine($"ASR duration probe failed; assuming {FallbackDurationSec:0}s");
        return FallbackDurationSec;
    }

    public static async Task<string> ExtractWavAsync(
        string mediaPath,
        double startSec,
        double durationSec,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? httpHeaders = null)
    {
        var dll = MpvLocator.Find()
            ?? throw new InvalidOperationException(Loc.Get("Main.Status.MpvMissing"));

        var wav = Path.Combine(
            Path.GetTempPath(),
            "transub-asr-" + Guid.NewGuid().ToString("N") + ".wav");

        try
        {
            await LibmpvHeadless.ExtractWavAsync(
                    mediaPath, wav, startSec, durationSec, dll, httpHeaders, ct)
                .ConfigureAwait(false);
            return wav;
        }
        catch (OperationCanceledException)
        {
            TryDeleteTemp(wav);
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteTemp(wav);
            var detail = ex.Message;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail)
                ? Loc.Get("AsrAudioExtract.Failed")
                : Loc.Format("AsrAudioExtract.FailedDetail", detail));
        }
    }

    public static void TryDeleteTemp(string? wavPath)
    {
        if (string.IsNullOrWhiteSpace(wavPath)) return;
        try
        {
            if (File.Exists(wavPath))
                File.Delete(wavPath);
        }
        catch
        {
            // ignore
        }
    }
}
