namespace TransubPlayer.Services;

/// <summary>
/// First-run default for <see cref="AppSettings.TenVadEnabled"/> from local hardware.
/// TEN VAD itself is tiny; the gate avoids enabling the extra scan path on very weak boxes.
/// </summary>
internal static class TenVadDefaults
{
    /// <summary>
    /// Recommend ON when the machine has mid+ CPU or a discrete GPU;
    /// OFF on 1–2 core integrated-only devices with little RAM.
    /// </summary>
    public static bool RecommendEnabled()
    {
        var cores = Math.Max(1, Environment.ProcessorCount);
        var hasDiscrete = GpuAdapterProbe.PreferredDiscrete is not null;
        var ramGb = TryEstimateRamGb();

        // Ultraportable / very constrained: skip the extra native path by default.
        if (cores <= 2 && !hasDiscrete && ramGb is < 4.0)
            return false;

        // Mid/strong: ON — silence skip reduces Whisper load.
        if (hasDiscrete || cores >= 4)
            return true;

        // 3-core / unknown mid tier: ON when RAM is comfortable.
        return ramGb is null or >= 6.0;
    }

    public static string DescribeForLog()
    {
        var cores = Environment.ProcessorCount;
        var discrete = GpuAdapterProbe.PreferredDiscrete;
        var ram = TryEstimateRamGb();
        var on = RecommendEnabled();
        var ramText = ram is null ? "?" : ram.Value.ToString("0.#");
        var gpu = discrete?.Description ?? "integrated/none";
        return $"TEN VAD default={(on ? "on" : "off")} · cores={cores} · ram≈{ramText}GiB · gpu={gpu}";
    }

    private static double? TryEstimateRamGb()
    {
        try
        {
            var bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (bytes <= 0)
                return null;
            return bytes / (1024.0 * 1024.0 * 1024.0);
        }
        catch
        {
            return null;
        }
    }
}
