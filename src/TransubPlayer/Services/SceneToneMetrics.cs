namespace TransubPlayer.Services;

/// <summary>Perceptual frame stats used by <see cref="SceneToneMapper"/> (0–100 luminance scale).</summary>
internal sealed class SceneToneMetrics
{
    public double MeanL { get; init; } = 50;
    public double MedianL { get; init; } = 50;
    public double StdL { get; init; } = 25;
    public double P5L { get; init; } = 10;
    public double P95L { get; init; } = 90;
    public double ShadowClip { get; init; }
    public double HighlightClip { get; init; }
    /// <summary>Approximate chroma magnitude (0 ≈ grey, ~20–40 typical).</summary>
    public double MeanChroma { get; init; } = 20;
    /// <summary>Warm(+) / cool(−) cast from yellow–blue axis.</summary>
    public double WarmthCast { get; init; }
    /// <summary>Laplacian variance proxy for softness (higher = sharper).</summary>
    public double SharpnessVar { get; init; } = 300;
}
