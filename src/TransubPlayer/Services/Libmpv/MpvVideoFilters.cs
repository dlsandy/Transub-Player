using System.Globalization;
using System.Text;

namespace TransubPlayer.Services.Libmpv;

/// <summary>
/// Build libmpv <c>vf</c> chains for color grade / LUT / picture enhance.
/// Uses mpv filter-list syntax (not one nested <c>lavfi=[…]</c>) so Windows
/// drive letters in LUT paths are not eaten as lavfi option separators.
/// </summary>
internal static class MpvVideoFilters
{
    public static string BuildChain(
        int shadows,
        int highlights,
        int temperature,
        string? lutPath,
        VideoEnhanceMode enhanceMode = VideoEnhanceMode.Off,
        VideoEnhanceContentKind enhanceContent = VideoEnhanceContentKind.General)
    {
        var parts = new List<string>();
        // 10-bit HEVC (gbrp10) + colorlevels/colorbalance can black-out or crush chroma.
        // Normalize to 8-bit planar RGB first — playback grade, not archival.
        var needsRgbGrade = shadows != 0 || highlights != 0 || temperature != 0;
        if (needsRgbGrade)
            parts.Add("format=gbrp");
        if (shadows != 0 || highlights != 0)
            parts.Add(BuildLevels(shadows, highlights));
        if (temperature != 0)
            parts.Add(BuildTemperature(temperature));
        if (!string.IsNullOrWhiteSpace(lutPath))
            parts.Add(BuildLut3d(lutPath));
        VideoEnhanceVf.Append(parts, enhanceMode, enhanceContent);

        return parts.Count == 0 ? "" : string.Join(',', parts);
    }

    /// <summary>mpv <c>lut3d</c> with a Windows-safe quoted path.</summary>
    public static string BuildLut3d(string lutPath)
    {
        var normalized = lutPath.Replace('\\', '/');
        return "lut3d=file=" + QuoteFilterPath(normalized) + ":interp=tetrahedral";
    }

    /// <summary>
    /// Quote a filesystem path for an mpv filter parameter.
    /// Escapes <c>"</c> and keeps forward slashes (ffmpeg/mpv prefer them on Windows).
    /// </summary>
    public static string QuoteFilterPath(string path)
    {
        var escaped = path
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        return "\"" + escaped + "\"";
    }

    private static string BuildLevels(int shadows, int highlights)
    {
        static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        double rimin = 0, gimin = 0, bimin = 0;
        double rimax = 1, gimax = 1, bimax = 1;
        double romin = 0, gomin = 0, bomin = 0;
        double romax = 1, gomax = 1, bomax = 1;

        if (shadows > 0)
        {
            var t = shadows / 100.0;
            romin = gomin = bomin = t * 0.32;
            rimax = gimax = bimax = 1.0 - t * 0.28;
        }
        else if (shadows < 0)
        {
            var crush = Math.Abs(shadows) / 100.0 * 0.28;
            rimin = gimin = bimin = crush;
        }

        if (highlights > 0)
        {
            var t = highlights / 100.0;
            rimax = gimax = bimax = Clamp01(Math.Min(rimax, 1.0 - t * 0.26));
        }
        else if (highlights < 0)
        {
            var t = Math.Abs(highlights) / 100.0;
            romax = gomax = bomax = Clamp01(1.0 - t * 0.34);
        }

        // Symmetric RGB remap — do not use preserve=lum (redundant here; unstable on 10-bit paths).
        var sb = new StringBuilder("colorlevels=");
        sb.Append("rimin=").Append(F(rimin));
        sb.Append(":gimin=").Append(F(gimin));
        sb.Append(":bimin=").Append(F(bimin));
        sb.Append(":rimax=").Append(F(rimax));
        sb.Append(":gimax=").Append(F(gimax));
        sb.Append(":bimax=").Append(F(bimax));
        sb.Append(":romin=").Append(F(romin));
        sb.Append(":gomin=").Append(F(gomin));
        sb.Append(":bomin=").Append(F(bomin));
        sb.Append(":romax=").Append(F(romax));
        sb.Append(":gomax=").Append(F(gomax));
        sb.Append(":bomax=").Append(F(bomax));
        return sb.ToString();
    }

    private static string BuildTemperature(int temperature)
    {
        static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        var t = Math.Clamp(temperature, -100, 100) / 100.0;
        var shadow = t * 0.16;
        var mid = t * 0.22;
        var high = t * 0.14;
        return "colorbalance="
            + "rs=" + F(shadow) + ":gs=0:bs=" + F(-shadow)
            + ":rm=" + F(mid) + ":gm=0:bm=" + F(-mid)
            + ":rh=" + F(high) + ":gh=0:bh=" + F(-high);
    }
}
