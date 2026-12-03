namespace TransubPlayer.Core.Timing;

/// <summary>
/// Post-ASR cheap timing polish: energy edge tighten + PCM valley sentence split.
/// Ported from Transub3 <c>asr-start-snap-core</c> / <c>acoustic-sentence-split-core</c> (no ForcedAligner).
/// </summary>
public sealed class TimingPolishOptions
{
    /// <summary><c>off</c> | <c>auto</c> | <c>on</c>.</summary>
    public string Mode { get; init; } = "auto";

    /// <summary>Soft / sparse dialogue profile (looser duration thresholds, larger max shift).</summary>
    public bool SoftProfile { get; init; }

    public int MaxStartSnaps { get; init; } = 48;
    public int MaxSentenceSplits { get; init; } = 24;

    /// <summary>Absolute media time of the PCM buffer start.</summary>
    public double WindowStartSec { get; init; }

    /// <summary>Exclusive end of the ASR extract window (island clamp).</summary>
    public double WindowEndSec { get; init; }

    public int SampleRate { get; init; } = PcmEnergyAnalyzer.DefaultSampleRate;

    public static string NormalizeMode(string? value)
    {
        var s = (value ?? "auto").Trim().ToLowerInvariant();
        if (s is "false" or "0" or "off" or "no" or "none") return "off";
        if (s is "true" or "1" or "on" or "always") return "on";
        return "auto";
    }

    public static bool ShouldRun(string? mode)
        => NormalizeMode(mode) is "auto" or "on";

    /// <summary>Treat Transub soft-AV / anime-ish profiles as soft timing.</summary>
    public static bool IsSoftContentProfile(string? contentProfile)
    {
        var p = (contentProfile ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(p)) return false;
        return p is "av_soft" or "soft" || p.Contains("soft", StringComparison.Ordinal);
    }
}
