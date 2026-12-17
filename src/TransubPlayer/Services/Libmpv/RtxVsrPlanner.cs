using System.Globalization;
using System.Runtime.InteropServices;

namespace TransubPlayer.Services.Libmpv;

/// <summary>
/// Plan NVIDIA RTX Video Super Resolution via mpv <c>vf=d3d11vpp</c>
/// (driver stream extension — same path as Chromium / stock mpv).
/// </summary>
internal static class RtxVsrPlanner
{
    private const int SmRemoteSession = 0x1000;
    private const double MaxScale = 4.0;

    internal enum SkipReason
    {
        None,
        Disabled,
        NoNvidia,
        RemoteSession,
        SoftDecode,
        WaitingSize,
        NoUpscale,
    }

    internal readonly record struct Decision(
        bool Active,
        double Scale,
        SkipReason Skip);

    /// <summary>DXGI sees an NVIDIA adapter.</summary>
    public static bool IsGpuEligible()
        => GpuAdapterProbe.Adapters.Any(a => a.IsNvidia)
           || GpuAdapterProbe.PreferredDiscrete?.IsNvidia == true;

    /// <summary>hwdec preference can yield zero-copy D3D11VA frames.</summary>
    public static bool IsHwDecEligible(string? hwDecPreference)
    {
        var hw = (hwDecPreference ?? "auto").Trim().ToLowerInvariant();
        return hw is not ("no" or "off");
    }

    public static bool IsRemoteSession()
    {
        try { return GetSystemMetrics(SmRemoteSession) != 0; }
        catch { return false; }
    }

    /// <summary>
    /// Scale factor for <c>d3d11vpp</c>: fit panel (letterbox-aware), floored to 0.1.
    /// Null when dimensions are unknown or not upscaling.
    /// </summary>
    public static double? ComputeScale(int videoW, int videoH, int panelW, int panelH)
    {
        if (videoW <= 0 || videoH <= 0 || panelW <= 0 || panelH <= 0)
            return null;

        var scale = Math.Min(panelW / (double)videoW, panelH / (double)videoH);
        scale = Math.Floor(scale * 10.0) / 10.0;
        if (scale <= 1.0)
            return null;
        if (scale > MaxScale)
            scale = MaxScale;
        return scale;
    }

    public static Decision Evaluate(
        bool wanted,
        string? hwDecPreference,
        int videoW,
        int videoH,
        int panelW,
        int panelH)
    {
        if (!wanted)
            return new Decision(false, 0, SkipReason.Disabled);
        if (!IsGpuEligible())
            return new Decision(false, 0, SkipReason.NoNvidia);
        if (IsRemoteSession())
            return new Decision(false, 0, SkipReason.RemoteSession);
        if (!IsHwDecEligible(hwDecPreference))
            return new Decision(false, 0, SkipReason.SoftDecode);
        if (videoW <= 0 || videoH <= 0 || panelW <= 0 || panelH <= 0)
            return new Decision(false, 0, SkipReason.WaitingSize);

        // Do not reuse VideoEnhance hysteresis — mild upscales (e.g. 1.05–1.12×) must still engage VSR.
        var scale = ComputeScale(videoW, videoH, panelW, panelH);
        if (scale is null)
            return new Decision(false, 0, SkipReason.NoUpscale);

        return new Decision(true, scale.Value, SkipReason.None);
    }

    /// <summary>
    /// Keep zero-copy D3D11VA while VSR is active or still waiting for size
    /// (so lavfi copy filters do not steal the hwdec path before the first frame size).
    /// </summary>
    public static bool PreferZeroCopy(Decision d)
        => d.Active || d.Skip is SkipReason.WaitingSize;

    public static string BuildFilter(double scale)
    {
        var s = scale.ToString("0.#", CultureInfo.InvariantCulture);
        // format=nv12: NVIDIA VSR path is most reliable on 8-bit NV12 hardware frames
        // (10-bit/HDR sources otherwise often scale with the driver extension idle).
        return "d3d11vpp=scaling-mode=nvidia:scale=" + s + ":format=nv12";
    }

    public static string FormatSkip(SkipReason reason) => reason switch
    {
        SkipReason.Disabled => "off",
        SkipReason.NoNvidia => "no-nvidia",
        SkipReason.RemoteSession => "remote-session",
        SkipReason.SoftDecode => "soft-decode",
        SkipReason.WaitingSize => "waiting-size",
        SkipReason.NoUpscale => "1:1",
        _ => "n/a",
    };


    public static string DecisionKey(Decision d)
        => d.Active
            ? "on:" + d.Scale.ToString("0.#", CultureInfo.InvariantCulture)
            : "skip:" + FormatSkip(d.Skip);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
