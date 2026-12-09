namespace TransubPlayer.Services;

/// <summary>Maps preference (+ optional frame metrics) to grade params and an optional built-in LUT id.</summary>
internal static class SceneToneMapper
{
    public sealed record Result(ColorGradeParams Grade, string? LutId);

    public static Result Map(
        SceneTonePreference preference,
        SceneToneMetrics? metrics,
        SceneToneIntensity intensity = SceneToneIntensity.Medium)
    {
        var grade = Baseline(preference);
        var lutId = DefaultLut(preference, metrics);

        if (metrics is not null)
            ApplyMetrics(preference, metrics, grade, ref lutId);

        ScaleIntensity(grade, intensity);
        grade.Normalize();
        ClampLook(preference, grade);
        return new Result(grade, lutId);
    }

    private static void ScaleIntensity(ColorGradeParams g, SceneToneIntensity intensity)
    {
        var f = SceneToneIntensities.Factor(intensity);
        if (Math.Abs(f - 1.0) < 0.01)
            return;
        static int S(int v, double factor) => (int)Math.Round(v * factor);
        g.Brightness = S(g.Brightness, f);
        g.Contrast = S(g.Contrast, f);
        g.Saturation = S(g.Saturation, f);
        g.Gamma = S(g.Gamma, f);
        g.Hue = S(g.Hue, f);
        g.Temperature = S(g.Temperature, f);
        g.Shadows = S(g.Shadows, f);
        g.Highlights = S(g.Highlights, f);
        g.Sharpness = S(g.Sharpness, f);
    }

    /// <summary>True when the current frame stats differ enough to warrant a re-grade.</summary>
    public static bool MetricsChangedEnough(SceneToneMetrics? previous, SceneToneMetrics next)
    {
        if (previous is null)
            return true;
        return Math.Abs(previous.MedianL - next.MedianL) >= 7
               || Math.Abs(previous.WarmthCast - next.WarmthCast) >= 3.5
               || Math.Abs(previous.StdL - next.StdL) >= 5
               || Math.Abs(previous.MeanChroma - next.MeanChroma) >= 6
               || Math.Abs(previous.SharpnessVar - next.SharpnessVar) >= 90;
    }

    public static bool GradeChangedEnough(ColorGradeParams? previous, ColorGradeParams next)
    {
        if (previous is null)
            return true;
        return Math.Abs(previous.Brightness - next.Brightness) >= 3
               || Math.Abs(previous.Contrast - next.Contrast) >= 3
               || Math.Abs(previous.Saturation - next.Saturation) >= 3
               || Math.Abs(previous.Temperature - next.Temperature) >= 3
               || Math.Abs(previous.Shadows - next.Shadows) >= 4
               || Math.Abs(previous.Highlights - next.Highlights) >= 4
               || Math.Abs(previous.Sharpness - next.Sharpness) >= 4
               || Math.Abs(previous.Gamma - next.Gamma) >= 3;
    }

    /// <summary>Short Chinese/log tag for the detected look (not Loc — diagnostics).</summary>
    public static string DescribeScene(SceneToneMetrics m)
    {
        if (m.WarmthCast > 6 && m.MedianL < 48)
            return "暗黄";
        if (m.WarmthCast > 6)
            return "偏黄";
        if (m.WarmthCast < -5)
            return "偏冷";
        if (m.MedianL < 36)
            return "暗场";
        if (m.MedianL > 64)
            return "亮场";
        if (m.StdL < 20)
            return "平淡";
        return "中性";
    }

    private static ColorGradeParams Baseline(SceneTonePreference preference) => preference switch
    {
        SceneTonePreference.Vivid => new ColorGradeParams
        {
            Contrast = 12,
            Saturation = 14,
            Shadows = 4,
            Highlights = -4,
            Sharpness = 8,
        },
        SceneTonePreference.Cinematic => new ColorGradeParams
        {
            Contrast = 8,
            Saturation = 4,
            Temperature = 8,
            Shadows = 6,
            Highlights = -6,
            Sharpness = 4,
        },
        SceneTonePreference.Film => new ColorGradeParams
        {
            Contrast = 4,
            Saturation = -6,
            Temperature = 10,
            Shadows = 8,
            Highlights = -4,
            Gamma = 4,
        },
        SceneTonePreference.Atmosphere => new ColorGradeParams
        {
            Contrast = -4,
            Saturation = -12,
            Shadows = 12,
            Highlights = -2,
            Temperature = -4,
            Sharpness = -4,
        },
        // De-amber + clear: crush the milky black floor (fog), snap contrast, no midtone haze.
        SceneTonePreference.EraRefresh => new ColorGradeParams
        {
            Brightness = 0,
            Contrast = 18,
            Saturation = 2,
            Gamma = -2,
            Temperature = -12,
            Shadows = -8,
            Highlights = -8,
            Sharpness = 34,
        },
        SceneTonePreference.Bright => new ColorGradeParams
        {
            Brightness = 10,
            Contrast = 6,
            Shadows = 14,
            Highlights = -2,
            Gamma = 4,
            Saturation = 2,
        },
        SceneTonePreference.Warm => new ColorGradeParams
        {
            Contrast = 4,
            Saturation = 6,
            Temperature = 14,
            Shadows = 6,
            Highlights = -4,
            Sharpness = 2,
        },
        SceneTonePreference.Cool => new ColorGradeParams
        {
            Contrast = 6,
            Saturation = 2,
            Temperature = -14,
            Shadows = 4,
            Highlights = -6,
            Sharpness = 4,
        },
        SceneTonePreference.Anime => new ColorGradeParams
        {
            Contrast = 10,
            Saturation = 16,
            Shadows = 4,
            Highlights = -6,
            Sharpness = 12,
            Gamma = -2,
        },
        _ => new ColorGradeParams
        {
            Shadows = 6,
            Highlights = -4,
            Contrast = 4,
            Saturation = 2,
        },
    };

    private static string? DefaultLut(SceneTonePreference preference, SceneToneMetrics? metrics) => preference switch
    {
        SceneTonePreference.Vivid => "contrast-punch",
        SceneTonePreference.Cinematic => "warm-cinema",
        SceneTonePreference.Film => "vintage-film",
        SceneTonePreference.Atmosphere => metrics is { MedianL: < 38 }
            ? "cool-night"
            : "soft-pastel",
        SceneTonePreference.EraRefresh => "era-refresh",
        SceneTonePreference.Bright => "soft-pastel",
        SceneTonePreference.Warm => "warm-cinema",
        SceneTonePreference.Cool => "cool-night",
        SceneTonePreference.Anime => "contrast-punch",
        _ => null,
    };

    private static void ApplyMetrics(
        SceneTonePreference preference,
        SceneToneMetrics m,
        ColorGradeParams g,
        ref string? lutId)
    {
        // Exposure / brightness from median luminance — stronger so dark/bright scenes diverge.
        if (m.MedianL < 42)
        {
            // Era-refresh: tiny rescue only — large lifts recreate the milky fog.
            var liftCap = preference == SceneTonePreference.EraRefresh ? 4 : 16;
            var lift = Clamp((48 - m.MedianL) * (preference == SceneTonePreference.EraRefresh ? 0.28 : 0.7), 0, liftCap);
            g.Brightness = SoftAdd(g.Brightness, (int)Math.Round(lift));
        }
        else if (m.MedianL > 60 && (m.P95L > 90 || m.HighlightClip > 0.02))
        {
            g.Brightness = SoftAdd(g.Brightness, -(int)Math.Round(Clamp((m.MedianL - 54) * 0.45, 3, 14)));
        }

        if (preference == SceneTonePreference.EraRefresh)
        {
            // Flat / milky frames: deepen blacks further; only uncrush when heavily clipped.
            if (m.ShadowClip > 0.025)
                g.Shadows = SoftAdd(g.Shadows, 6);
            else if (m.StdL < 22 || m.P5L > 12)
                g.Shadows = SoftAdd(g.Shadows, -4);
        }
        else if (m.P5L < 15 || m.ShadowClip > 0.005)
        {
            // Soft lift only — large colorlevels lifts crush 10-bit / limited-range footage.
            var shadows = Clamp((15 - m.P5L) * 1.4 + m.ShadowClip * 70, 3, 16);
            g.Shadows = SoftAdd(g.Shadows, (int)Math.Round(shadows * 0.45));
        }

        if (m.P95L > 90 || m.HighlightClip > 0.02)
        {
            var hi = Clamp((m.P95L - 88) * 1.6 + m.HighlightClip * 70, 4, 24);
            g.Highlights = SoftAdd(g.Highlights, -(int)Math.Round(hi * 0.5));
        }

        if (m.StdL < 22)
            g.Contrast = SoftAdd(g.Contrast, (int)Math.Round(Clamp(
                (24 - m.StdL) * (preference == SceneTonePreference.EraRefresh ? 1.15 : 0.9),
                0,
                preference == SceneTonePreference.EraRefresh ? 20 : 16)));
        else if (m.StdL > 34)
            g.Contrast = SoftAdd(g.Contrast, -(int)Math.Round(Clamp((m.StdL - 30) * 0.5, 0, 10)));

        if (m.MeanChroma < 18)
            g.Saturation = SoftAdd(g.Saturation, (int)Math.Round(Clamp((20 - m.MeanChroma) * 0.9, 2, 14)));
        else if (m.MeanChroma > 32 && preference != SceneTonePreference.Vivid)
            g.Saturation = SoftAdd(g.Saturation, -(int)Math.Round(Clamp((m.MeanChroma - 30) * 0.5, 0, 8)));

        // WarmthCast > 0 ≈ yellow/amber cast → cool down
        if (Math.Abs(m.WarmthCast) > 2.5)
        {
            var cool = -m.WarmthCast * (preference == SceneTonePreference.EraRefresh ? 1.35 : 1.0);
            g.Temperature = SoftAdd(g.Temperature, (int)Math.Round(Clamp(cool, -22, 18)));
        }

        if (preference == SceneTonePreference.EraRefresh)
        {
            // Warmth already scaled above (1.35×); do not stack another temperature nudge.
            if (m.MeanChroma > 28)
                g.Saturation = SoftAdd(g.Saturation, -4);
            if (m.SharpnessVar < 180)
                g.Sharpness = SoftAdd(g.Sharpness, 6);
            else if (m.SharpnessVar < 280)
                g.Sharpness = SoftAdd(g.Sharpness, 3);
            lutId = "era-refresh";
        }
        else if (m.SharpnessVar < 160)
        {
            g.Sharpness = SoftAdd(g.Sharpness, 6);
        }
    }

    private static void ClampLook(SceneTonePreference preference, ColorGradeParams g)
    {
        // Keep looks gentle for playback; era-refresh may go further on sharpness / black crush.
        // Shadow caps stay tighter than other knobs — vf colorlevels is the fragile path on 10-bit.
        var maxAbs = preference == SceneTonePreference.EraRefresh ? 36 : 28;
        var brightHi = preference switch
        {
            SceneTonePreference.EraRefresh => 10,
            SceneTonePreference.Bright => 22,
            _ => maxAbs,
        };
        var shadowHi = preference switch
        {
            SceneTonePreference.EraRefresh => 8,
            SceneTonePreference.Bright => 22,
            _ => 18,
        };
        var shadowLo = preference == SceneTonePreference.EraRefresh ? -22 : -16;
        var gammaHi = preference switch
        {
            SceneTonePreference.EraRefresh => 4,
            SceneTonePreference.Bright => 14,
            _ => 18,
        };
        var satHi = preference == SceneTonePreference.Anime ? 32 : maxAbs;
        var sharpHi = preference switch
        {
            SceneTonePreference.EraRefresh => 40,
            SceneTonePreference.Anime => 28,
            _ => 22,
        };
        g.Brightness = ClampInt(g.Brightness, -maxAbs, brightHi);
        g.Contrast = ClampInt(g.Contrast, -maxAbs, maxAbs);
        g.Saturation = ClampInt(g.Saturation, -maxAbs, satHi);
        g.Gamma = ClampInt(g.Gamma, -18, gammaHi);
        g.Hue = ClampInt(g.Hue, -12, 12);
        g.Temperature = ClampInt(
            g.Temperature,
            preference == SceneTonePreference.EraRefresh ? -30 : -22,
            preference is SceneTonePreference.Warm ? 28 : 22);
        g.Shadows = ClampInt(g.Shadows, shadowLo, shadowHi);
        g.Highlights = ClampInt(g.Highlights, -maxAbs, maxAbs);
        g.Sharpness = ClampInt(g.Sharpness, -16, sharpHi);
    }

    private static int SoftAdd(int current, int delta) => current + delta;

    private static double Clamp(double v, double lo, double hi)
        => v < lo ? lo : v > hi ? hi : v;

    private static int ClampInt(int v, int lo, int hi)
        => v < lo ? lo : v > hi ? hi : v;
}
