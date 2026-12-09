namespace TransubPlayer.Services;

/// <summary>
/// mpv property bags for <see cref="VideoEnhanceMode"/>.
/// Heavy ewa scalers only when upscaling; 1:1 keeps deband + CAS (cheap).
/// </summary>
internal static class VideoEnhanceProfiles
{
    internal sealed record Profile(
        string Scale,
        string CScale,
        string DScale,
        bool Deband,
        int DebandIterations,
        double DebandThreshold,
        double DebandRange,
        double DebandGrain,
        bool SigmoidUpscaling,
        bool CorrectDownscaling,
        bool LinearDownscaling,
        double ScaleAntiring,
        double CScaleAntiring,
        double ScaleBlur,
        string DitherDepth,
        /// <summary>Extra mpv <c>sharpen</c>; kept tiny — CAS does the visible work.</summary>
        double SharpenBias);

    public static Profile For(
        VideoEnhanceMode mode,
        VideoEnhanceContentKind content = VideoEnhanceContentKind.General,
        bool upscaling = true)
    {
        if (mode == VideoEnhanceMode.Off)
            return OffProfile;

        var baseProfile = (mode, content) switch
        {
            (VideoEnhanceMode.Light, VideoEnhanceContentKind.Anime) => LightAnime,
            (VideoEnhanceMode.Enhance, VideoEnhanceContentKind.Anime) => EnhanceAnime,
            (VideoEnhanceMode.Light, VideoEnhanceContentKind.SoftWeb) => LightSoft,
            (VideoEnhanceMode.Enhance, VideoEnhanceContentKind.SoftWeb) => EnhanceSoft,
            (VideoEnhanceMode.Light, _) => LightGeneral,
            _ => EnhanceGeneral,
        };

        return upscaling ? baseProfile : WithNativeScalers(baseProfile);
    }

    /// <summary>mpv defaults for <c>vo=gpu</c> (restore when enhance is off).</summary>
    private static readonly Profile OffProfile = new(
        Scale: "lanczos",
        CScale: "bilinear",
        DScale: "mitchell",
        Deband: false,
        DebandIterations: 1,
        DebandThreshold: 32,
        DebandRange: 16,
        DebandGrain: 48,
        SigmoidUpscaling: false,
        CorrectDownscaling: false,
        LinearDownscaling: false,
        ScaleAntiring: 0,
        CScaleAntiring: 0,
        ScaleBlur: 0,
        DitherDepth: "no",
        SharpenBias: 0);

    private static readonly Profile LightGeneral = new(
        Scale: "ewa_lanczos",
        CScale: "ewa_lanczossoft",
        DScale: "mitchell",
        Deband: true,
        DebandIterations: 2,
        DebandThreshold: 64,
        DebandRange: 16,
        DebandGrain: 32,
        SigmoidUpscaling: true,
        CorrectDownscaling: true,
        LinearDownscaling: true,
        ScaleAntiring: 0.4,
        CScaleAntiring: 0.4,
        ScaleBlur: -0.6,
        DitherDepth: "auto",
        SharpenBias: 0.45);

    private static readonly Profile EnhanceGeneral = new(
        Scale: "ewa_lanczossharp",
        CScale: "ewa_lanczossoft",
        DScale: "hermite",
        Deband: true,
        DebandIterations: 4,
        DebandThreshold: 80,
        DebandRange: 20,
        DebandGrain: 48,
        SigmoidUpscaling: true,
        CorrectDownscaling: true,
        LinearDownscaling: true,
        ScaleAntiring: 0.8,
        CScaleAntiring: 0.8,
        ScaleBlur: -1.0,
        DitherDepth: "auto",
        SharpenBias: 0.85);

    /// <summary>Anime: weaker deband (preserve flat fills), slightly sharper CAS path via shaders.</summary>
    private static readonly Profile LightAnime = LightGeneral with
    {
        DebandIterations = 1,
        DebandThreshold = 48,
        DebandRange = 12,
        DebandGrain = 16,
        ScaleBlur = -0.4,
        SharpenBias = 0.40,
    };

    private static readonly Profile EnhanceAnime = EnhanceGeneral with
    {
        DebandIterations = 2,
        DebandThreshold = 56,
        DebandRange = 14,
        DebandGrain = 24,
        ScaleBlur = -0.7,
        SharpenBias = 0.75,
    };

    /// <summary>Soft / low-bitrate: more deband, avoid sharpening mosquito noise.</summary>
    private static readonly Profile LightSoft = LightGeneral with
    {
        DebandIterations = 3,
        DebandThreshold = 72,
        DebandRange = 18,
        DebandGrain = 40,
        ScaleBlur = -0.3,
        SharpenBias = 0.25,
    };

    private static readonly Profile EnhanceSoft = EnhanceGeneral with
    {
        DebandIterations = 4,
        DebandThreshold = 88,
        DebandRange = 22,
        DebandGrain = 56,
        ScaleBlur = -0.5,
        SharpenBias = 0.50,
    };

    private static Profile WithNativeScalers(Profile p) => p with
    {
        Scale = "lanczos",
        CScale = "bilinear",
        DScale = "mitchell",
        SigmoidUpscaling = false,
        CorrectDownscaling = false,
        LinearDownscaling = false,
        ScaleAntiring = 0,
        CScaleAntiring = 0,
        ScaleBlur = 0,
    };
}
