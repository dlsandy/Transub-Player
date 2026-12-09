using System.Runtime.InteropServices;

namespace TransubPlayer.Core.Libmpv;

/// <summary>P/Invoke surface for <c>libmpv-2.dll</c> (client + render).</summary>
public static class LibMpvNative
{
    public const string DllFileName = "libmpv-2.dll";

    public const int MpvFormatNone = 0;
    public const int MpvFormatString = 1;
    public const int MpvFormatFlag = 3;
    public const int MpvFormatInt64 = 4;
    public const int MpvFormatDouble = 5;
    public const int MpvFormatNode = 6;
    public const int MpvFormatNodeArray = 7;
    public const int MpvFormatNodeMap = 8;

    public const int MpvEventNone = 0;
    public const int MpvEventShutdown = 1;
    public const int MpvEventEndFile = 7;
    public const int MpvEventPropertyChange = 22;

    public const int MpvRenderParamInvalid = 0;
    public const int MpvRenderParamApiType = 1;
    public const int MpvRenderParamBlockForTargetTime = 12;
    public const int MpvRenderParamD3d11InitParams = 21;
    public const int MpvRenderParamD3d11Fbo = 22;

    public const string MpvRenderApiTypeD3d11 = "d3d11";

    private static readonly object Gate = new();
    private static IntPtr _lib;
    private static volatile bool _ready;
    private static bool _loadAttempted;
    private static string? _loadError;
    private static string? _resolvedPath;

    private static MpvCreateDelegate? _create;
    private static MpvInitializeDelegate? _initialize;
    private static MpvDestroyDelegate? _destroy;
    private static MpvTerminateDestroyDelegate? _terminateDestroy;
    private static MpvSetOptionStringDelegate? _setOptionString;
    private static MpvCommandDelegate? _command;
    private static MpvSetPropertyDelegate? _setProperty;
    private static MpvSetPropertyStringDelegate? _setPropertyString;
    private static MpvGetPropertyDelegate? _getProperty;
    private static MpvObservePropertyDelegate? _observeProperty;
    private static MpvWaitEventDelegate? _waitEvent;
    private static MpvSetWakeupCallbackDelegate? _setWakeupCallback;
    private static MpvErrorStringDelegate? _errorString;
    private static MpvFreeDelegate? _free;
    private static MpvRenderContextCreateDelegate? _renderCreate;
    private static MpvRenderContextFreeDelegate? _renderFree;
    private static MpvRenderContextRenderDelegate? _renderRender;
    private static MpvRenderContextSetUpdateCallbackDelegate? _renderSetUpdate;
    private static MpvRenderContextUpdateDelegate? _renderUpdate;

    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _ready && _create is not null;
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

    public static void EnsureLoaded(string? preferredDllPath = null)
    {
        if (_ready) return;
        lock (Gate)
        {
            if (_ready) return;
            if (_loadAttempted && preferredDllPath is null) return;
            _loadAttempted = true;
            IntPtr lib = IntPtr.Zero;
            try
            {
                var path = preferredDllPath;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    path = LocateLibrary();
                if (path is null)
                {
                    _loadError = DllFileName + " not found (run tools/fetch-mpv.ps1)";
                    return;
                }

                if (!NativeLibrary.TryLoad(path, out lib))
                {
                    _loadError = "NativeLibrary.TryLoad failed: " + path;
                    return;
                }

                _lib = lib;
                _resolvedPath = path;
                _create = Load<MpvCreateDelegate>("mpv_create");
                _initialize = Load<MpvInitializeDelegate>("mpv_initialize");
                _destroy = Load<MpvDestroyDelegate>("mpv_destroy");
                _terminateDestroy = Load<MpvTerminateDestroyDelegate>("mpv_terminate_destroy");
                _setOptionString = Load<MpvSetOptionStringDelegate>("mpv_set_option_string");
                _command = Load<MpvCommandDelegate>("mpv_command");
                _setProperty = Load<MpvSetPropertyDelegate>("mpv_set_property");
                _setPropertyString = Load<MpvSetPropertyStringDelegate>("mpv_set_property_string");
                _getProperty = Load<MpvGetPropertyDelegate>("mpv_get_property");
                _observeProperty = Load<MpvObservePropertyDelegate>("mpv_observe_property");
                _waitEvent = Load<MpvWaitEventDelegate>("mpv_wait_event");
                _setWakeupCallback = Load<MpvSetWakeupCallbackDelegate>("mpv_set_wakeup_callback");
                _errorString = Load<MpvErrorStringDelegate>("mpv_error_string");
                _free = Load<MpvFreeDelegate>("mpv_free");
                _renderCreate = Load<MpvRenderContextCreateDelegate>("mpv_render_context_create");
                _renderFree = Load<MpvRenderContextFreeDelegate>("mpv_render_context_free");
                _renderRender = Load<MpvRenderContextRenderDelegate>("mpv_render_context_render");
                _renderSetUpdate = Load<MpvRenderContextSetUpdateCallbackDelegate>("mpv_render_context_set_update_callback");
                _renderUpdate = Load<MpvRenderContextUpdateDelegate>("mpv_render_context_update");

                if (_create is null || _initialize is null || _terminateDestroy is null)
                {
                    _loadError = "libmpv exports incomplete";
                    NativeLibrary.Free(_lib);
                    _lib = IntPtr.Zero;
                    ClearDelegates();
                    return;
                }

                // Publish only after every required export is wired — avoids a race where
                // another thread sees _lib != 0 with null delegates.
                _ready = true;
            }
            catch (Exception ex)
            {
                _loadError = ex.Message;
                if (_lib != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(_lib); } catch { /* ignore */ }
                    _lib = IntPtr.Zero;
                }
                else if (lib != IntPtr.Zero)
                {
                    try { NativeLibrary.Free(lib); } catch { /* ignore */ }
                }

                ClearDelegates();
                _ready = false;
            }
        }
    }

    private static void ClearDelegates()
    {
        _create = null;
        _initialize = null;
        _destroy = null;
        _terminateDestroy = null;
        _setOptionString = null;
        _command = null;
        _setProperty = null;
        _setPropertyString = null;
        _getProperty = null;
        _observeProperty = null;
        _waitEvent = null;
        _setWakeupCallback = null;
        _errorString = null;
        _free = null;
        _renderCreate = null;
        _renderFree = null;
        _renderRender = null;
        _renderSetUpdate = null;
        _renderUpdate = null;
    }

    public static IntPtr Create()
    {
        EnsureLoaded();
        if (_create is null) throw new InvalidOperationException(_loadError ?? "libmpv unavailable");
        var h = _create();
        if (h == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");
        return h;
    }

    public static int Initialize(IntPtr handle) => _initialize!(handle);

    public static void Destroy(IntPtr handle) => _destroy?.Invoke(handle);

    public static void TerminateDestroy(IntPtr handle) => _terminateDestroy?.Invoke(handle);

    public static int SetOptionString(IntPtr handle, string name, string value)
        => _setOptionString!(handle, name, value);

    public static int Command(IntPtr handle, IntPtr args)
        => _command!(handle, args);

    public static int SetProperty(IntPtr handle, string name, int format, IntPtr data)
        => _setProperty!(handle, name, format, data);

    public static int SetPropertyString(IntPtr handle, string name, string value)
        => _setPropertyString!(handle, name, value);

    public static int GetProperty(IntPtr handle, string name, int format, IntPtr data)
        => _getProperty!(handle, name, format, data);

    public static int ObserveProperty(IntPtr handle, ulong replyUserdata, string name, int format)
        => _observeProperty!(handle, replyUserdata, name, format);

    public static IntPtr WaitEvent(IntPtr handle, double timeout)
        => _waitEvent!(handle, timeout);

    public static void SetWakeupCallback(IntPtr handle, MpvWakeupCallback? cb, IntPtr data)
        => _setWakeupCallback!(handle, cb, data);

    public static string ErrorString(int error)
    {
        if (_errorString is null) return "error " + error;
        var p = _errorString(error);
        return p == IntPtr.Zero ? "error " + error : Marshal.PtrToStringUTF8(p) ?? "error " + error;
    }

    public static void Free(IntPtr ptr) => _free?.Invoke(ptr);

    public static int RenderContextCreate(out IntPtr ctx, IntPtr mpv, IntPtr paramsPtr)
        => _renderCreate!(out ctx, mpv, paramsPtr);

    public static void RenderContextFree(IntPtr ctx) => _renderFree?.Invoke(ctx);

    public static int RenderContextRender(IntPtr ctx, IntPtr paramsPtr)
        => _renderRender!(ctx, paramsPtr);

    public static void RenderContextSetUpdateCallback(IntPtr ctx, MpvRenderUpdateCallback? cb, IntPtr data)
        => _renderSetUpdate!(ctx, cb, data);

    public static ulong RenderContextUpdate(IntPtr ctx)
        => _renderUpdate is null ? 0 : _renderUpdate(ctx);

    private static T? Load<T>(string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(_lib, name, out var addr) || addr == IntPtr.Zero)
            return null;
        return Marshal.GetDelegateForFunctionPointer<T>(addr);
    }

    private static string? LocateLibrary()
    {
        foreach (var c in Candidates())
        {
            if (File.Exists(c))
                return Path.GetFullPath(c);
        }
        return null;
    }

    public static IEnumerable<string> Candidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "mpv", DllFileName);
        yield return Path.Combine(AppContext.BaseDirectory, DllFileName);
        yield return Path.Combine(Directory.GetCurrentDirectory(), "mpv", DllFileName);
        yield return Path.Combine(Directory.GetCurrentDirectory(), "native", "mpv", DllFileName);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
            yield return Path.Combine(dir.FullName, "native", "mpv", DllFileName);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void MpvWakeupCallback(IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void MpvRenderUpdateCallback(IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvCreateDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvInitializeDelegate(IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvDestroyDelegate(IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvTerminateDestroyDelegate(IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvSetOptionStringDelegate(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvCommandDelegate(IntPtr ctx, IntPtr args);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvSetPropertyDelegate(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvSetPropertyStringDelegate(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvGetPropertyDelegate(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvObservePropertyDelegate(IntPtr ctx, ulong userdata, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvWaitEventDelegate(IntPtr ctx, double timeout);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvSetWakeupCallbackDelegate(IntPtr ctx, MpvWakeupCallback? cb, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MpvErrorStringDelegate(int error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvFreeDelegate(IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvRenderContextCreateDelegate(out IntPtr res, IntPtr mpv, IntPtr parameters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvRenderContextFreeDelegate(IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MpvRenderContextRenderDelegate(IntPtr ctx, IntPtr parameters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MpvRenderContextSetUpdateCallbackDelegate(IntPtr ctx, MpvRenderUpdateCallback? callback, IntPtr callbackCtx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate ulong MpvRenderContextUpdateDelegate(IntPtr ctx);

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEvent
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvRenderParam
    {
        public int Type;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvD3d11InitParams
    {
        public IntPtr Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvD3d11Fbo
    {
        public IntPtr Tex;
    }
}
