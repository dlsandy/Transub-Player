using System.Runtime.InteropServices;

namespace TransubPlayer.Core.Libmpv;

/// <summary>In-process libmpv handle — commands, properties, wakeup event drain.</summary>
public sealed class LibmpvCore : IDisposable
{
    private readonly object _lock = new();
    private IntPtr _handle;
    private GCHandle _selfPin;
    private LibMpvNative.MpvWakeupCallback? _wakeupKeepAlive;
    private bool _disposed;
    private int _drainScheduled; // 0/1 — coalesce wakeup → DrainEvents

    public IntPtr Handle
    {
        get { lock (_lock) return _handle; }
    }

    public bool IsAlive
    {
        get { lock (_lock) return _handle != IntPtr.Zero; }
    }

    public Action<string, LibmpvValue>? OnProperty { get; set; }
    public Action? OnEof { get; set; }
    public Action? OnShutdown { get; set; }
    /// <summary>Invoked from mpv wakeup thread. Prefer scheduling <see cref="DrainEvents"/> on a safe thread.</summary>
    public Action? OnWakeup { get; set; }

    public void Create(string? dllPath = null, bool forRender = true, bool oneShot = false)
    {
        lock (_lock)
        {
            if (_handle != IntPtr.Zero) return;
            LibMpvNative.EnsureLoaded(dllPath);
            if (!LibMpvNative.IsAvailable)
                throw new InvalidOperationException(LibMpvNative.LoadError ?? "libmpv unavailable");

            _handle = LibMpvNative.Create();
            if (forRender)
                SetOptionLocked("vo", "libmpv");
            else
                SetOptionLocked("vo", "null");

            // oneShot: encode / wav / remux — exit at EOF instead of pausing on last frame.
            // Always idle=yes until loadfile; idle=no with an empty playlist can quit before load.
            SetOptionLocked("keep-open", oneShot ? "no" : "yes");
            SetOptionLocked("idle", "yes");
            SetOptionLocked("osc", "no");
            SetOptionLocked("input-default-bindings", "no");
            SetOptionLocked("input-vo-keyboard", "no");
            SetOptionLocked("ytdl", "no");
            SetOptionLocked("terminal", "no");
            SetOptionLocked("msg-level", "all=warn");
            SetOptionLocked("volume-max", "130");
            SetOptionLocked("force-window", "no");

            _selfPin = GCHandle.Alloc(this);
            _wakeupKeepAlive = static data =>
            {
                if (data == IntPtr.Zero) return;
                try
                {
                    var target = GCHandle.FromIntPtr(data).Target;
                    if (target is not LibmpvCore core || core._disposed) return;
                    core.OnWakeup?.Invoke();
                }
                catch
                {
                    // Callback may race dispose; never throw into native.
                }
            };
            LibMpvNative.SetWakeupCallback(_handle, _wakeupKeepAlive, GCHandle.ToIntPtr(_selfPin));
        }
    }

    public void Initialize()
    {
        lock (_lock)
        {
            EnsureHandle();
            var err = LibMpvNative.Initialize(_handle);
            if (err < 0)
            {
                var msg = LibMpvNative.ErrorString(err);
                // Clear wakeup before destroy so the pin is not freed while native can still call in.
                LibMpvNative.SetWakeupCallback(_handle, null, IntPtr.Zero);
                LibMpvNative.Destroy(_handle);
                _handle = IntPtr.Zero;
                if (_selfPin.IsAllocated)
                    _selfPin.Free();
                _wakeupKeepAlive = null;
                throw new InvalidOperationException("mpv_initialize: " + msg);
            }
        }
    }

    public void SetOption(string name, string value)
    {
        lock (_lock)
        {
            EnsureHandle();
            SetOptionLocked(name, value);
        }
    }

    public void Observe(string name, ulong id, int format)
    {
        lock (_lock)
        {
            EnsureHandle();
            _ = LibMpvNative.ObserveProperty(_handle, id, name, format);
        }
    }

    public int Command(params string[] args)
    {
        lock (_lock)
        {
            EnsureHandle();
            return CommandLocked(args);
        }
    }

    public bool TryCommand(params string[] args)
    {
        try { return Command(args) >= 0; }
        catch (ObjectDisposedException) { return false; }
    }

    public void SetProperty(string name, string value)
    {
        lock (_lock)
        {
            EnsureHandle();
            _ = LibMpvNative.SetPropertyString(_handle, name, value);
        }
    }

    public bool TrySetProperty(string name, string value)
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return false;
            return LibMpvNative.SetPropertyString(_handle, name, value) >= 0;
        }
    }

    public void SetProperty(string name, bool value)
    {
        lock (_lock)
        {
            EnsureHandle();
            var v = value ? 1 : 0;
            unsafe
            {
                _ = LibMpvNative.SetProperty(_handle, name, LibMpvNative.MpvFormatFlag, (IntPtr)(&v));
            }
        }
    }

    public void SetProperty(string name, int value)
    {
        lock (_lock)
        {
            EnsureHandle();
            long v = value;
            unsafe
            {
                _ = LibMpvNative.SetProperty(_handle, name, LibMpvNative.MpvFormatInt64, (IntPtr)(&v));
            }
        }
    }

    public void SetProperty(string name, double value)
    {
        lock (_lock)
        {
            EnsureHandle();
            var v = value;
            unsafe
            {
                _ = LibMpvNative.SetProperty(_handle, name, LibMpvNative.MpvFormatDouble, (IntPtr)(&v));
            }
        }
    }

    public double? GetDouble(string name)
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return null;
            double v = 0;
            int err;
            unsafe
            {
                err = LibMpvNative.GetProperty(_handle, name, LibMpvNative.MpvFormatDouble, (IntPtr)(&v));
            }
            if (err < 0 || !double.IsFinite(v)) return null;
            return v;
        }
    }

    public bool? GetFlag(string name)
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return null;
            int v = 0;
            int err;
            unsafe
            {
                err = LibMpvNative.GetProperty(_handle, name, LibMpvNative.MpvFormatFlag, (IntPtr)(&v));
            }
            if (err < 0) return null;
            return v != 0;
        }
    }

    public string? GetString(string name)
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return null;
            IntPtr ptr = IntPtr.Zero;
            int err;
            unsafe
            {
                err = LibMpvNative.GetProperty(
                    _handle, name, LibMpvNative.MpvFormatString, (IntPtr)(&ptr));
            }
            if (err < 0 || ptr == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUTF8(ptr); }
            finally { LibMpvNative.Free(ptr); }
        }
    }

    /// <summary>
    /// Try to mark a coalesced drain; returns true once until <see cref="DrainEvents"/> clears it.
    /// Use from <see cref="OnWakeup"/> to avoid flooding the dispatcher.
    /// </summary>
    public bool TryScheduleDrain()
        => Interlocked.CompareExchange(ref _drainScheduled, 1, 0) == 0;

    public void DrainEvents()
    {
        Interlocked.Exchange(ref _drainScheduled, 0);
        while (true)
        {
            // Copy event payload under the lock — mpv_event* is invalid after the next
            // wait_event or after terminate_destroy (which can run once we release _lock).
            int eventId;
            string propName = "";
            var propValue = LibmpvValue.None;
            lock (_lock)
            {
                if (_handle == IntPtr.Zero || _disposed) return;
                var evPtr = LibMpvNative.WaitEvent(_handle, 0);
                if (evPtr == IntPtr.Zero) return;
                var ev = Marshal.PtrToStructure<LibMpvNative.MpvEvent>(evPtr);
                eventId = ev.EventId;
                if (eventId == LibMpvNative.MpvEventNone) return;

                if (eventId == LibMpvNative.MpvEventPropertyChange && ev.Data != IntPtr.Zero)
                {
                    var prop = Marshal.PtrToStructure<LibMpvNative.MpvEventProperty>(ev.Data);
                    propName = prop.Name == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(prop.Name) ?? "";
                    propValue = ReadPropertyValue(prop);
                }
            }

            if (eventId == LibMpvNative.MpvEventPropertyChange)
            {
                try { OnProperty?.Invoke(propName, propValue); }
                catch { /* UI handlers must not break the drain loop */ }
                continue;
            }

            if (eventId == LibMpvNative.MpvEventEndFile)
            {
                try { OnEof?.Invoke(); } catch { /* ignore */ }
                continue;
            }

            if (eventId == LibMpvNative.MpvEventShutdown)
            {
                try { OnShutdown?.Invoke(); } catch { /* ignore */ }
                continue;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        IntPtr h;
        lock (_lock)
        {
            h = _handle;
            _handle = IntPtr.Zero;
            if (h != IntPtr.Zero)
            {
                // Drop wakeup first so native won't call into a disposing managed object.
                LibMpvNative.SetWakeupCallback(h, null, IntPtr.Zero);
            }
        }

        // Let an in-flight wakeup observe _disposed before we free the pin / destroy.
        Thread.Sleep(1);

        if (h != IntPtr.Zero)
            LibMpvNative.TerminateDestroy(h);

        if (_selfPin.IsAllocated)
            _selfPin.Free();
        _wakeupKeepAlive = null;
        OnWakeup = null;
        OnProperty = null;
        OnEof = null;
        OnShutdown = null;
    }

    private void EnsureHandle()
    {
        if (_handle == IntPtr.Zero)
            throw new ObjectDisposedException(nameof(LibmpvCore));
    }

    private void SetOptionLocked(string name, string value)
        => _ = LibMpvNative.SetOptionString(_handle, name, value);

    private int CommandLocked(string[] args)
    {
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++)
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            ptrs[^1] = IntPtr.Zero;

            unsafe
            {
                fixed (IntPtr* p = ptrs)
                    return LibMpvNative.Command(_handle, (IntPtr)p);
            }
        }
        finally
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (ptrs[i] != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(ptrs[i]);
            }
        }
    }

    private static LibmpvValue ReadPropertyValue(LibMpvNative.MpvEventProperty prop)
    {
        if (prop.Data == IntPtr.Zero) return LibmpvValue.None;
        if (prop.Format == LibMpvNative.MpvFormatDouble)
            return LibmpvValue.FromDouble(Marshal.PtrToStructure<double>(prop.Data));
        if (prop.Format == LibMpvNative.MpvFormatFlag)
            return LibmpvValue.FromBool(Marshal.PtrToStructure<int>(prop.Data) != 0);
        if (prop.Format == LibMpvNative.MpvFormatInt64)
            return LibmpvValue.FromDouble(Marshal.PtrToStructure<long>(prop.Data));
        return LibmpvValue.None;
    }
}

public readonly struct LibmpvValue
{
    public enum Kind : byte { None, Bool, Double }

    public Kind Type { get; }
    public bool BoolValue { get; }
    public double DoubleValue { get; }

    private LibmpvValue(Kind type, bool b, double d)
    {
        Type = type;
        BoolValue = b;
        DoubleValue = d;
    }

    public static LibmpvValue None => new(Kind.None, false, 0);
    public static LibmpvValue FromBool(bool v) => new(Kind.Bool, v, 0);
    public static LibmpvValue FromDouble(double v) => new(Kind.Double, false, v);
}
