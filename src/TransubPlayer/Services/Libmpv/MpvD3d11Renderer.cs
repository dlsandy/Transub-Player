using System.Runtime.InteropServices;
using System.Windows.Threading;
using TransubPlayer.Core.Libmpv;

namespace TransubPlayer.Services.Libmpv;

/// <summary>
/// libmpv D3D11 render API → DXGI swapchain on an HWND (no <c>wid</c> embed).
/// Rendering runs on a dedicated thread — never on the WPF dispatcher — so Present/GPU
/// work cannot starve Input / property-drain (frozen clicks + stuck seek bar).
/// </summary>
internal sealed class MpvD3d11Renderer : IDisposable
{
    private const ulong RenderUpdateFrame = 1UL << 0;

    private readonly object _gate = new();
    private readonly AutoResetEvent _renderKick = new(false);
    private IntPtr _device;
    private IntPtr _context;
    private IntPtr _factory;
    private bool _factoryIsV2;
    private IntPtr _swapChain;
    private IntPtr _backBuffer;
    private IntPtr _renderCtx;
    private IntPtr _hwnd;
    private int _width;
    private int _height;
    private bool _disposed;
    private GCHandle _selfPin;
    private LibMpvNative.MpvRenderUpdateCallback? _updateKeepAlive;
    private Thread? _renderThread;
    private volatile bool _renderStop;
    private int _renderPending; // 0/1

    public bool IsReady
    {
        get { lock (_gate) return _renderCtx != IntPtr.Zero && _swapChain != IntPtr.Zero; }
    }

    /// <summary>Current swapchain / HWND client size (pixels).</summary>
    public (int Width, int Height) PanelSize
    {
        get { lock (_gate) return (_width, _height); }
    }

    /// <summary>Fires on the render thread when the HWND client size changes.</summary>
    public event Action<int, int>? PanelSizeChanged;

    public void Attach(LibmpvCore core, IntPtr hwnd, Dispatcher dispatcher)
    {
        _ = dispatcher; // API compat — render must not touch the WPF dispatcher.
        if (hwnd == IntPtr.Zero)
            throw new InvalidOperationException("HWND not ready for D3D11 render.");
        if (core.Handle == IntPtr.Zero)
            throw new InvalidOperationException("libmpv handle missing.");

        StopRenderThread();

        lock (_gate)
        {
            DetachLocked();
            _hwnd = hwnd;
            CreateDeviceLocked();
            CreateSwapChainLocked();
            CreateRenderContextLocked(core.Handle);

            _selfPin = GCHandle.Alloc(this);
            _updateKeepAlive = static data =>
            {
                if (data == IntPtr.Zero) return;
                try
                {
                    if (GCHandle.FromIntPtr(data).Target is not MpvD3d11Renderer self || self._disposed)
                        return;
                    self.ScheduleRender();
                }
                catch
                {
                    // never throw into native
                }
            };
            LibMpvNative.RenderContextSetUpdateCallback(
                _renderCtx, _updateKeepAlive, GCHandle.ToIntPtr(_selfPin));
        }

        StartRenderThread();
        ScheduleRender();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRenderThread();
        lock (_gate)
            DetachLocked();
        _renderKick.Dispose();
    }

    private void StartRenderThread()
    {
        _renderStop = false;
        _renderThread = new Thread(RenderLoop)
        {
            IsBackground = true,
            Name = "mpv-d3d11-render",
            Priority = ThreadPriority.AboveNormal,
        };
        _renderThread.Start();
    }

    private void StopRenderThread()
    {
        _renderStop = true;
        try { _renderKick.Set(); } catch { /* disposed */ }
        var t = _renderThread;
        _renderThread = null;
        if (t is null || !t.IsAlive) return;
        // Must join before DetachLocked frees the render context / device under Present.
        if (!t.Join(millisecondsTimeout: 5000))
            t.Join(millisecondsTimeout: 15000);
    }

    private void ScheduleRender()
    {
        if (_disposed || _renderStop) return;
        Interlocked.Exchange(ref _renderPending, 1);
        try { _renderKick.Set(); } catch { /* disposed */ }
    }

    private void RenderLoop()
    {
        while (!_renderStop)
        {
            _renderKick.WaitOne(250);
            if (_renderStop) break;

            Interlocked.Exchange(ref _renderPending, 0);
            try { RenderFrameCore(); }
            catch { /* never kill the render thread */ }

            // Callbacks during RenderFrameCore set pending=1; drain them without sleeping.
            while (!_renderStop && Interlocked.CompareExchange(ref _renderPending, 0, 1) == 1)
            {
                try { RenderFrameCore(); }
                catch { /* ignore */ }
            }
        }
    }

    private void RenderFrameCore()
    {
        var notifyResize = false;
        var notifyW = 0;
        var notifyH = 0;
        IntPtr swapChain = IntPtr.Zero;
        var syncInterval = 1u;
        var presentFlags = 0u;

        lock (_gate)
        {
            if (_disposed || _renderStop || _renderCtx == IntPtr.Zero || _swapChain == IntPtr.Zero)
                return;

            var resized = EnsureSizeLocked();
            if (resized)
            {
                notifyResize = true;
                notifyW = _width;
                notifyH = _height;
            }

            // Flip-model Present requires releasing every reference to the current back buffer first.
            if (_backBuffer == IntPtr.Zero)
            {
                try { _backBuffer = D3d11Native.SwapChainGetBuffer(_swapChain, 0); }
                catch { return; }
            }

            var flags = LibMpvNative.RenderContextUpdate(_renderCtx);
            if (!resized && (flags & RenderUpdateFrame) == 0)
                return;

            var fbo = new LibMpvNative.MpvD3d11Fbo { Tex = _backBuffer };
            var blockForTarget = 0; // swapchain Present owns vsync; do not stall shutdown on video-timing-offset
            unsafe
            {
                LibMpvNative.MpvD3d11Fbo* fboPtr = &fbo;
                Span<LibMpvNative.MpvRenderParam> ps = stackalloc LibMpvNative.MpvRenderParam[3];
                ps[0] = new LibMpvNative.MpvRenderParam
                {
                    Type = LibMpvNative.MpvRenderParamD3d11Fbo,
                    Data = (IntPtr)fboPtr,
                };
                ps[1] = new LibMpvNative.MpvRenderParam
                {
                    Type = LibMpvNative.MpvRenderParamBlockForTargetTime,
                    Data = (IntPtr)(&blockForTarget),
                };
                ps[2] = new LibMpvNative.MpvRenderParam { Type = 0, Data = IntPtr.Zero };

                fixed (LibMpvNative.MpvRenderParam* p = ps)
                    _ = LibMpvNative.RenderContextRender(_renderCtx, (IntPtr)p);
            }

            ReleaseBackBufferLocked();
            swapChain = _swapChain;
            if (_renderStop)
            {
                syncInterval = 0;
                presentFlags = D3d11Native.DxgiPresentDoNotWait;
            }
        }

        // Present outside _gate so Dispose/StopRenderThread is not blocked on vsync.
        if (swapChain != IntPtr.Zero)
        {
            var hr = D3d11Native.SwapChainPresent(swapChain, syncInterval, presentFlags);
            if (hr == D3d11Native.DxgiErrorDeviceRemoved || hr == D3d11Native.DxgiErrorInvalidCall)
            {
                // Next frame GetBuffer / resize path will recover or fail cleanly.
            }
        }

        if (notifyResize)
        {
            try { PanelSizeChanged?.Invoke(notifyW, notifyH); }
            catch { /* listener */ }
        }
    }

    /// <returns>True when the swapchain backbuffer was recreated.</returns>
    private bool EnsureSizeLocked()
    {
        if (_hwnd == IntPtr.Zero || _swapChain == IntPtr.Zero) return false;
        if (!D3d11Native.GetClientRect(_hwnd, out var rc)) return false;
        var w = rc.Width;
        var h = rc.Height;
        if (w == _width && h == _height) return false;
        // size update continues below; PanelSizeChanged raised after successful resize

        ReleaseBackBufferLocked();
        try
        {
            D3d11Native.SwapChainResizeBuffers(_swapChain, (uint)w, (uint)h);
            _width = w;
            _height = h;
            _backBuffer = D3d11Native.SwapChainGetBuffer(_swapChain, 0);
            return true;
        }
        catch
        {
            try
            {
                if (_backBuffer == IntPtr.Zero)
                    _backBuffer = D3d11Native.SwapChainGetBuffer(_swapChain, 0);
            }
            catch
            {
                _backBuffer = IntPtr.Zero;
            }

            return false;
        }
    }

    private void CreateDeviceLocked()
    {
        // Prefer the same discrete adapter mpv uses for d3d11va (via d3d11-adapter=…).
        var adapterToken = GpuAdapterProbe.PreferredMpvD3d11Adapter();
        var adapter = D3d11Native.FindAdapterByNameToken(adapterToken);
        try
        {
            if (!TryCreateDevice(adapter, withVideoSupport: true)
                && !TryCreateDevice(adapter, withVideoSupport: false))
            {
                if (adapter != IntPtr.Zero)
                {
                    D3d11Native.ComRelease(adapter);
                    adapter = IntPtr.Zero;
                }

                if (!TryCreateDevice(IntPtr.Zero, withVideoSupport: true)
                    && !TryCreateDevice(IntPtr.Zero, withVideoSupport: false))
                {
                    throw new InvalidOperationException("D3D11CreateDevice failed on all adapters");
                }
            }
        }
        finally
        {
            if (adapter != IntPtr.Zero)
                D3d11Native.ComRelease(adapter);
        }

        _factory = D3d11Native.CreateFactoryForDevice(_device, out _factoryIsV2);
        try { D3d11Native.MakeWindowAssociation(_factory, _hwnd, D3d11Native.DxgiMwaNoAltEnter); }
        catch { /* non-fatal */ }
    }

    private bool TryCreateDevice(IntPtr adapter, bool withVideoSupport)
    {
        var driverType = adapter == IntPtr.Zero
            ? D3d11Native.D3dDriverTypeHardware
            : D3d11Native.D3dDriverTypeUnknown;
        var flags = D3d11Native.D3d11CreateDeviceBgraSupport;
        if (withVideoSupport)
            flags |= D3d11Native.D3d11CreateDeviceVideoSupport;

        var hr = D3d11Native.D3D11CreateDevice(
            adapter,
            driverType,
            IntPtr.Zero,
            flags,
            IntPtr.Zero,
            0,
            D3d11Native.D3d11SdkVersion,
            out var device,
            out _,
            out var context);
        if (hr < 0 || device == IntPtr.Zero)
            return false;

        _device = device;
        _context = context;
        // Attach + render + d3d11va share this device — protect the immediate context.
        D3d11Native.EnableMultithreadProtection(device);
        return true;
    }

    private void CreateSwapChainLocked()
    {
        if (!D3d11Native.GetClientRect(_hwnd, out var rc))
            throw new InvalidOperationException("GetClientRect failed");
        _width = Math.Max(1, rc.Width);
        _height = Math.Max(1, rc.Height);

        if (_factoryIsV2)
        {
            var desc = new D3d11Native.SwapChainDesc1
            {
                Width = (uint)_width,
                Height = (uint)_height,
                Format = D3d11Native.DxgiFormatB8G8R8A8Unorm,
                Stereo = 0,
                SampleDesc = new D3d11Native.DxgiSampleDesc { Count = 1, Quality = 0 },
                BufferUsage = D3d11Native.DxgiUsageRenderTargetOutput,
                BufferCount = 2,
                Scaling = D3d11Native.DxgiScalingStretch,
                SwapEffect = D3d11Native.DxgiSwapEffectFlipDiscard,
                AlphaMode = 0,
                Flags = 0,
            };
            try
            {
                _swapChain = D3d11Native.CreateSwapChainForHwnd(_factory, _device, _hwnd, ref desc);
            }
            catch
            {
                _factoryIsV2 = false;
            }
        }

        if (_swapChain == IntPtr.Zero)
        {
            var legacy = new D3d11Native.SwapChainDesc
            {
                BufferDesc = new D3d11Native.DxgiModeDesc
                {
                    Width = (uint)_width,
                    Height = (uint)_height,
                    RefreshRate = new D3d11Native.DxgiRational { Numerator = 0, Denominator = 1 },
                    Format = D3d11Native.DxgiFormatB8G8R8A8Unorm,
                    ScanlineOrdering = 0,
                    Scaling = 0,
                },
                SampleDesc = new D3d11Native.DxgiSampleDesc { Count = 1, Quality = 0 },
                BufferUsage = D3d11Native.DxgiUsageRenderTargetOutput,
                BufferCount = 2,
                OutputWindow = _hwnd,
                Windowed = 1,
                SwapEffect = D3d11Native.DxgiSwapEffectDiscard,
                Flags = 0,
            };
            _swapChain = D3d11Native.CreateSwapChainLegacy(_factory, _device, ref legacy);
        }

        _backBuffer = D3d11Native.SwapChainGetBuffer(_swapChain, 0);
    }

    private void CreateRenderContextLocked(IntPtr mpv)
    {
        var init = new LibMpvNative.MpvD3d11InitParams { Device = _device };
        var api = Marshal.StringToCoTaskMemUTF8(LibMpvNative.MpvRenderApiTypeD3d11);
        var initPin = GCHandle.Alloc(init, GCHandleType.Pinned);
        try
        {
            Span<LibMpvNative.MpvRenderParam> ps = stackalloc LibMpvNative.MpvRenderParam[3];
            ps[0] = new LibMpvNative.MpvRenderParam
            {
                Type = LibMpvNative.MpvRenderParamApiType,
                Data = api,
            };
            ps[1] = new LibMpvNative.MpvRenderParam
            {
                Type = LibMpvNative.MpvRenderParamD3d11InitParams,
                Data = initPin.AddrOfPinnedObject(),
            };
            ps[2] = new LibMpvNative.MpvRenderParam { Type = 0, Data = IntPtr.Zero };

            int err;
            unsafe
            {
                fixed (LibMpvNative.MpvRenderParam* p = ps)
                    err = LibMpvNative.RenderContextCreate(out _renderCtx, mpv, (IntPtr)p);
            }

            if (err < 0 || _renderCtx == IntPtr.Zero)
                throw new InvalidOperationException("mpv_render_context_create: " + LibMpvNative.ErrorString(err));
        }
        finally
        {
            initPin.Free();
            Marshal.FreeCoTaskMem(api);
        }
    }

    private void DetachLocked()
    {
        if (_renderCtx != IntPtr.Zero)
        {
            LibMpvNative.RenderContextSetUpdateCallback(_renderCtx, null, IntPtr.Zero);
            // Let any in-flight update callback observe null before we free the pin.
            Thread.Sleep(1);
            LibMpvNative.RenderContextFree(_renderCtx);
            _renderCtx = IntPtr.Zero;
        }

        ReleaseBackBufferLocked();

        if (_swapChain != IntPtr.Zero)
        {
            D3d11Native.ComRelease(_swapChain);
            _swapChain = IntPtr.Zero;
        }

        if (_factory != IntPtr.Zero)
        {
            D3d11Native.ComRelease(_factory);
            _factory = IntPtr.Zero;
        }
        _factoryIsV2 = false;

        if (_context != IntPtr.Zero)
        {
            D3d11Native.ComRelease(_context);
            _context = IntPtr.Zero;
        }

        if (_device != IntPtr.Zero)
        {
            D3d11Native.ComRelease(_device);
            _device = IntPtr.Zero;
        }

        // Free pin only after callback cleared + render context freed.
        if (_selfPin.IsAllocated)
            _selfPin.Free();
        _updateKeepAlive = null;
        _hwnd = IntPtr.Zero;
        _width = _height = 0;
        Interlocked.Exchange(ref _renderPending, 0);
    }

    private void ReleaseBackBufferLocked()
    {
        if (_backBuffer == IntPtr.Zero) return;
        D3d11Native.ComRelease(_backBuffer);
        _backBuffer = IntPtr.Zero;
    }
}
