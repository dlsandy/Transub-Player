using System.Runtime.InteropServices;

namespace TransubPlayer.Services;

/// <summary>
/// Loads <c>ten_vad.dll</c> (TEN Framework) and exposes create/process/destroy.
/// Soft-fails when the native library is missing — ASR continues without VAD.
/// </summary>
internal static class TenVadNative
{
    internal const int DefaultHopSize = 256;
    internal const float DefaultThreshold = 0.5f;
    internal const int SampleRate = 16_000;

    private static readonly object Gate = new();
    private static IntPtr _lib;
    private static CreateDelegate? _create;
    private static ProcessDelegate? _process;
    private static DestroyDelegate? _destroy;
    private static bool _loadAttempted;
    private static string? _loadError;
    private static string? _resolvedPath;

    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _lib != IntPtr.Zero && _create is not null && _process is not null && _destroy is not null;
        }
    }

    public static string? LoadError
    {
        get
        {
            EnsureLoaded();
            return _loadError;
        }
    }

    public static string? LibraryPath
    {
        get
        {
            EnsureLoaded();
            return _resolvedPath;
        }
    }

    public static TenVadSession? TryCreate(int hopSize = DefaultHopSize, float threshold = DefaultThreshold)
    {
        EnsureLoaded();
        if (_create is null || _process is null || _destroy is null)
            return null;

        hopSize = hopSize is 160 or 256 ? hopSize : DefaultHopSize;
        threshold = Math.Clamp(threshold, 0.05f, 0.95f);
        var rc = _create(out var handle, (nuint)hopSize, threshold);
        if (rc != 0 || handle == IntPtr.Zero)
            return null;
        return new TenVadSession(handle, hopSize, _process, _destroy);
    }

    private static void EnsureLoaded()
    {
        if (_loadAttempted)
            return;
        lock (Gate)
        {
            if (_loadAttempted)
                return;
            _loadAttempted = true;
            try
            {
                var path = LocateLibrary();
                if (path is null)
                {
                    _loadError = "ten_vad.dll not found (run tools/fetch-ten-vad.ps1)";
                    return;
                }

                if (!NativeLibrary.TryLoad(path, out _lib) || _lib == IntPtr.Zero)
                {
                    _loadError = "NativeLibrary.TryLoad failed: " + path;
                    _lib = IntPtr.Zero;
                    return;
                }

                _resolvedPath = path;
                _create = LoadExport<CreateDelegate>(_lib, "ten_vad_create");
                _process = LoadExport<ProcessDelegate>(_lib, "ten_vad_process");
                _destroy = LoadExport<DestroyDelegate>(_lib, "ten_vad_destroy");
                if (_create is null || _process is null || _destroy is null)
                {
                    _loadError = "ten_vad exports missing";
                    NativeLibrary.Free(_lib);
                    _lib = IntPtr.Zero;
                    _resolvedPath = null;
                }
            }
            catch (Exception ex)
            {
                _loadError = ex.Message;
                if (_lib != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(_lib); } catch { /* ignore */ }
                    _lib = IntPtr.Zero;
                }

                _resolvedPath = null;
            }
        }
    }

    private static T? LoadExport<T>(IntPtr lib, string name) where T : class
    {
        if (!NativeLibrary.TryGetExport(lib, name, out var addr) || addr == IntPtr.Zero)
            return null;
        return Marshal.GetDelegateForFunctionPointer<T>(addr);
    }

    public static string? LocateLibrary()
    {
        foreach (var candidate in CandidatePaths())
        {
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        return null;
    }

    private static IEnumerable<string> CandidatePaths()
    {
        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, "ten-vad", "ten_vad.dll");
        yield return Path.Combine(baseDir, "ten_vad.dll");
        yield return Path.Combine(AppPaths.ProjectRoot, "native", "ten-vad", "ten_vad.dll");
        yield return Path.Combine(AppPaths.NativeRoot, "ten-vad", "ten_vad.dll");
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int CreateDelegate(out IntPtr handle, nuint hopSize, float threshold);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ProcessDelegate(
        IntPtr handle,
        IntPtr audioData,
        nuint audioDataLength,
        out float outProbability,
        out int outFlag);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int DestroyDelegate(ref IntPtr handle);
}

/// <summary>One TEN VAD handle; dispose after scanning a clip.</summary>
internal sealed class TenVadSession : IDisposable
{
    private IntPtr _handle;
    private readonly int _hopSize;
    private readonly TenVadNative.ProcessDelegate _process;
    private readonly TenVadNative.DestroyDelegate _destroy;
    private bool _disposed;

    internal TenVadSession(
        IntPtr handle,
        int hopSize,
        TenVadNative.ProcessDelegate process,
        TenVadNative.DestroyDelegate destroy)
    {
        _handle = handle;
        _hopSize = hopSize;
        _process = process;
        _destroy = destroy;
    }

    public int HopSize => _hopSize;

    public bool TryProcess(short[] frame, int offset, out float probability, out bool isVoice)
    {
        probability = 0;
        isVoice = false;
        if (_disposed || _handle == IntPtr.Zero || frame is null)
            return false;
        if (offset < 0 || offset + _hopSize > frame.Length)
            return false;

        var pin = GCHandle.Alloc(frame, GCHandleType.Pinned);
        try
        {
            var ptr = IntPtr.Add(pin.AddrOfPinnedObject(), offset * sizeof(short));
            var rc = _process(_handle, ptr, (nuint)_hopSize, out probability, out var flag);
            if (rc != 0)
                return false;
            isVoice = flag != 0;
            return true;
        }
        finally
        {
            pin.Free();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_handle == IntPtr.Zero)
            return;
        try { _destroy(ref _handle); }
        catch { /* ignore */ }
        _handle = IntPtr.Zero;
    }
}
