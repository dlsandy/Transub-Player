namespace TransubPlayer.Services.Libmpv;

/// <summary>
/// lavfi fragments for picture enhance. Required for <c>vo=libmpv</c> + D3D11 render,
/// where <c>glsl-shaders</c> / VO <c>deband</c> often have no visible effect.
/// </summary>
internal static class VideoEnhanceVf
{
    public static void Append(
        List<string> parts,
        VideoEnhanceMode mode,
        VideoEnhanceContentKind content = VideoEnhanceContentKind.General)
    {
        if (mode == VideoEnhanceMode.Off || parts is null)
            return;

        var (unsharp, gradfun) = Spec(mode, content);
        // Order: deband/smooth banding first, then sharpen (avoids sharpening banding).
        if (!string.IsNullOrWhiteSpace(gradfun))
            parts.Add(gradfun);
        if (!string.IsNullOrWhiteSpace(unsharp))
            parts.Add(unsharp);
    }

    private static (string Unsharp, string Gradfun) Spec(
        VideoEnhanceMode mode,
        VideoEnhanceContentKind content)
    {
        // unsharp=lx:ly:la:cx:cy:ca — la is the visible knob (≈0.5 mild … 1.5 strong).
        // gradfun=strength:radius — reduces banding; keep modest to avoid plastic look.
        return (mode, content) switch
        {
            (VideoEnhanceMode.Light, VideoEnhanceContentKind.Anime) =>
                ("unsharp=5:5:0.75:5:5:0.0", "gradfun=0.7:10"),
            (VideoEnhanceMode.Enhance, VideoEnhanceContentKind.Anime) =>
                ("unsharp=5:5:1.35:5:5:0.15", "gradfun=0.9:12"),
            (VideoEnhanceMode.Light, VideoEnhanceContentKind.SoftWeb) =>
                ("unsharp=5:5:0.45:5:5:0.0", "gradfun=1.3:14"),
            (VideoEnhanceMode.Enhance, VideoEnhanceContentKind.SoftWeb) =>
                ("unsharp=5:5:0.85:5:5:0.1", "gradfun=1.7:16"),
            (VideoEnhanceMode.Light, _) =>
                ("unsharp=5:5:0.7:5:5:0.0", "gradfun=1.1:12"),
            _ =>
                ("unsharp=5:5:1.25:5:5:0.25", "gradfun=1.5:16"),
        };
    }
}
