using System.Globalization;
using System.IO;
using System.Text;

namespace TransubPlayer.Services;

/// <summary>
/// FidelityFX CAS GLSL hooks under <see cref="AppPaths.ShadersDir"/>.
/// Replaces the old 3×3 unsharp (fewer halos at 1:1). Strength is baked per file.
/// </summary>
internal static class VideoEnhanceShaders
{
    // Versioned names so upgrades overwrite stale unsharp / older CAS files.
    private const string LightGeneral = "enhance-cas-light-v2.glsl";
    private const string EnhanceGeneral = "enhance-cas-v2.glsl";
    private const string LightAnime = "enhance-cas-anime-light-v2.glsl";
    private const string EnhanceAnime = "enhance-cas-anime-v2.glsl";
    private const string LightSoft = "enhance-cas-soft-light-v2.glsl";
    private const string EnhanceSoft = "enhance-cas-soft-v2.glsl";

    public static void EnsureInstalled()
    {
        // Stronger CAS — secondary to vf unsharp; only helps when glsl hooks run.
        WriteShader(Path.Combine(AppPaths.ShadersDir, LightGeneral), BuildCas(0.55));
        WriteShader(Path.Combine(AppPaths.ShadersDir, EnhanceGeneral), BuildCas(0.85));
        WriteShader(Path.Combine(AppPaths.ShadersDir, LightAnime), BuildCas(0.65));
        WriteShader(Path.Combine(AppPaths.ShadersDir, EnhanceAnime), BuildCas(0.95));
        WriteShader(Path.Combine(AppPaths.ShadersDir, LightSoft), BuildCas(0.40));
        WriteShader(Path.Combine(AppPaths.ShadersDir, EnhanceSoft), BuildCas(0.65));
    }

    public static IReadOnlyList<string> ShaderPathsFor(
        VideoEnhanceMode mode,
        VideoEnhanceContentKind content = VideoEnhanceContentKind.General)
    {
        if (mode == VideoEnhanceMode.Off)
            return [];

        EnsureInstalled();
        var name = (mode, content) switch
        {
            (VideoEnhanceMode.Light, VideoEnhanceContentKind.Anime) => LightAnime,
            (VideoEnhanceMode.Enhance, VideoEnhanceContentKind.Anime) => EnhanceAnime,
            (VideoEnhanceMode.Light, VideoEnhanceContentKind.SoftWeb) => LightSoft,
            (VideoEnhanceMode.Enhance, VideoEnhanceContentKind.SoftWeb) => EnhanceSoft,
            (VideoEnhanceMode.Light, _) => LightGeneral,
            _ => EnhanceGeneral,
        };
        return [Path.Combine(AppPaths.ShadersDir, name)];
    }

    private static void WriteShader(string path, string contents)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                try
                {
                    if (string.Equals(File.ReadAllText(path), contents, StringComparison.Ordinal))
                        return;
                }
                catch { /* rewrite */ }
            }

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // menu still works with scaler/deband-only fallback
        }
    }

    /// <summary>
    /// Compact AMD FidelityFX CAS (MIT). <paramref name="sharpness"/> is 0…1.
    /// </summary>
    private static string BuildCas(double sharpness)
    {
        var s = Math.Clamp(sharpness, 0, 1).ToString("0.###", CultureInfo.InvariantCulture);
        // Concatenate to avoid raw-string `{}` vs C# interpolation clashes.
        return
            "//!DESC transub-enhance-cas\n" +
            "//!HOOK MAIN\n" +
            "//!BIND HOOKED\n" +
            "\n" +
            "// AMD FidelityFX Contrast Adaptive Sharpening (MIT)\n" +
            "#define SHARPNESS " + s + "\n" +
            "\n" +
            "vec4 hook() {\n" +
            "    // a b c\n" +
            "    // d e f\n" +
            "    // g h i\n" +
            "    vec3 a = HOOKED_texOff(vec2(-1.0, -1.0)).rgb;\n" +
            "    vec3 b = HOOKED_texOff(vec2( 0.0, -1.0)).rgb;\n" +
            "    vec3 c = HOOKED_texOff(vec2( 1.0, -1.0)).rgb;\n" +
            "    vec3 d = HOOKED_texOff(vec2(-1.0,  0.0)).rgb;\n" +
            "    vec3 e = HOOKED_tex(HOOKED_pos).rgb;\n" +
            "    vec3 f = HOOKED_texOff(vec2( 1.0,  0.0)).rgb;\n" +
            "    vec3 g = HOOKED_texOff(vec2(-1.0,  1.0)).rgb;\n" +
            "    vec3 h = HOOKED_texOff(vec2( 0.0,  1.0)).rgb;\n" +
            "    vec3 i = HOOKED_texOff(vec2( 1.0,  1.0)).rgb;\n" +
            "\n" +
            "    float mnR = min(min(min(d.r, e.r), min(f.r, b.r)), h.r);\n" +
            "    float mnG = min(min(min(d.g, e.g), min(f.g, b.g)), h.g);\n" +
            "    float mnB = min(min(min(d.b, e.b), min(f.b, b.b)), h.b);\n" +
            "    float mxR = max(max(max(d.r, e.r), max(f.r, b.r)), h.r);\n" +
            "    float mxG = max(max(max(d.g, e.g), max(f.g, b.g)), h.g);\n" +
            "    float mxB = max(max(max(d.b, e.b), max(f.b, b.b)), h.b);\n" +
            "\n" +
            "    mnR += min(mnR, min(min(a.r, c.r), min(g.r, i.r)));\n" +
            "    mnG += min(mnG, min(min(a.g, c.g), min(g.g, i.g)));\n" +
            "    mnB += min(mnB, min(min(a.b, c.b), min(g.b, i.b)));\n" +
            "    mxR += max(mxR, max(max(a.r, c.r), max(g.r, i.r)));\n" +
            "    mxG += max(mxG, max(max(a.g, c.g), max(g.g, i.g)));\n" +
            "    mxB += max(mxB, max(max(a.b, c.b), max(g.b, i.b)));\n" +
            "\n" +
            "    vec3 amp;\n" +
            "    amp.r = clamp(min(mnR, 2.0 - mxR) / max(mxR, 1e-5), 0.0, 1.0);\n" +
            "    amp.g = clamp(min(mnG, 2.0 - mxG) / max(mxG, 1e-5), 0.0, 1.0);\n" +
            "    amp.b = clamp(min(mnB, 2.0 - mxB) / max(mxB, 1e-5), 0.0, 1.0);\n" +
            "    amp = sqrt(amp);\n" +
            "\n" +
            "    float peak = -1.0 / mix(8.0, 5.0, clamp(SHARPNESS, 0.0, 1.0));\n" +
            "    vec3 w = amp * peak;\n" +
            "    vec3 outc = ((b + d + f + h) * w + e) / (1.0 + 4.0 * w);\n" +
            "    return vec4(outc, HOOKED_tex(HOOKED_pos).a);\n" +
            "}\n";
    }
}
