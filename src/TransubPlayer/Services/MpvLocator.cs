namespace TransubPlayer.Services;

/// <summary>Locates bundled <c>libmpv-2.dll</c> (in-process playback + headless tools).</summary>
internal static class MpvLocator
{
    public const string DllFileName = "libmpv-2.dll";

    private static string? _cachedPath;
    private static bool _cached;
    private static DateTime _cachedUtc;

    /// <summary>Full path to <c>libmpv-2.dll</c>, or null if missing.</summary>
    public static string? Find()
    {
        if (_cached && (DateTime.UtcNow - _cachedUtc).TotalSeconds < 60)
            return _cachedPath;

        string? found = null;
        foreach (var candidate in Candidates())
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
            {
                found = Path.GetFullPath(candidate);
                break;
            }
        }

        _cachedPath = found;
        _cached = true;
        _cachedUtc = DateTime.UtcNow;
        return found;
    }

    /// <summary>Directory that contains <c>libmpv-2.dll</c>, or null.</summary>
    public static string? FindDirectory()
    {
        var dll = Find();
        return dll is null ? null : Path.GetDirectoryName(dll);
    }

    public static void Invalidate()
    {
        _cached = false;
        _cachedPath = null;
    }

    public static IEnumerable<string> Candidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "mpv", DllFileName);
        yield return Path.Combine(AppPaths.NativeMpvDir, DllFileName);
        yield return Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "mpv", DllFileName));
    }
}
