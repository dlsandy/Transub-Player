using System.Runtime.InteropServices;

namespace TransubPlayer.Services.Libmpv;

/// <summary>Minimal D3D11 / DXGI P/Invoke for libmpv render swapchain.</summary>
internal static class D3d11Native
{
    public const uint D3d11SdkVersion = 7;
    public const uint D3d11CreateDeviceBgraSupport = 0x20;
    public const uint D3d11CreateDeviceVideoSupport = 0x800;
    public const int DxgiFormatB8G8R8A8Unorm = 87;
    public const int DxgiUsageRenderTargetOutput = 0x20;
    public const int DxgiScalingStretch = 0;
    public const int DxgiSwapEffectDiscard = 0;
    public const int DxgiSwapEffectFlipDiscard = 4;
    public const int DxgiSwapEffectSequential = 1;
    public const int D3dDriverTypeUnknown = 0;
    public const int D3dDriverTypeHardware = 1;
    public const uint DxgiMwaNoAltEnter = 2;
    public const uint DxgiAdapterFlagSoftware = 2;
    public const uint DxgiPresentDoNotWait = 0x00000008;
    public const int DxgiErrorDeviceRemoved = unchecked((int)0x887A0005);
    public const int DxgiErrorInvalidCall = unchecked((int)0x887A0001);

    public static readonly Guid IidIdxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    public static readonly Guid IidIdxgiFactory2 = new("50c83a1c-e297-4c0b-8d48-5798bd5c6e3e");
    public static readonly Guid IidIdxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    public static readonly Guid IidIdxgiAdapter = new("2411e7e1-12ac-4ccf-bd14-9798e8534dc0");
    public static readonly Guid IidId3d11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    public static readonly Guid IidId3d11Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");

    [DllImport("d3d11.dll", ExactSpelling = true)]
    public static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        out int pFeatureLevel,
        out IntPtr ppImmediateContext);

    [DllImport("dxgi.dll", ExactSpelling = true)]
    public static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [DllImport("dxgi.dll", ExactSpelling = true)]
    public static extern int CreateDXGIFactory2(uint flags, ref Guid riid, out IntPtr ppFactory);

    /// <summary>
    /// Find a hardware DXGI adapter whose description contains <paramref name="nameToken"/>
    /// (e.g. "NVIDIA" / "AMD"). Caller must <see cref="ComRelease"/> the result.
    /// </summary>
    public static IntPtr FindAdapterByNameToken(string? nameToken)
    {
        if (string.IsNullOrWhiteSpace(nameToken))
            return IntPtr.Zero;

        var iid = IidIdxgiFactory1;
        var hr = CreateDXGIFactory1(ref iid, out var factory);
        if (hr < 0 || factory == IntPtr.Zero)
            return IntPtr.Zero;

        try
        {
            var vt = Marshal.ReadIntPtr(factory);
            // IDXGIFactory1::EnumAdapters1 = vtable index 12
            var enumFn = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(
                Marshal.ReadIntPtr(vt, 12 * IntPtr.Size));

            for (uint i = 0; ; i++)
            {
                hr = enumFn(factory, i, out var adapter);
                if (hr < 0 || adapter == IntPtr.Zero)
                    break;

                var keep = false;
                try
                {
                    if (!TryGetAdapterDesc1(adapter, out var desc))
                        continue;
                    if ((desc.Flags & DxgiAdapterFlagSoftware) != 0)
                        continue;
                    var name = desc.Description?.Trim() ?? "";
                    if (name.Length == 0
                        || name.Contains("Microsoft Basic Render", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!name.Contains(nameToken, StringComparison.OrdinalIgnoreCase))
                        continue;

                    keep = true;
                    return adapter;
                }
                finally
                {
                    if (!keep)
                        ComRelease(adapter);
                }
            }
        }
        finally
        {
            ComRelease(factory);
        }

        return IntPtr.Zero;
    }

    private static bool TryGetAdapterDesc1(IntPtr adapter, out DxgiAdapterDesc1 desc)
    {
        desc = default;
        // IDXGIAdapter1 may be the same pointer as IDXGIAdapter from EnumAdapters1.
        var vt = Marshal.ReadIntPtr(adapter);
        // IDXGIAdapter1::GetDesc1 = vtable index 10 (after IDXGIAdapter's 8 + IDXGIObject inherited already counted in Adapter)
        // IDXGIObject(4) + IDXGIAdapter(4: EnumOutputs,GetDesc,CheckInterfaceSupport,GetDesc is slot...) 
        // Standard layout: GetDesc1 is slot 10 on IDXGIAdapter1.
        var fn = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(
            Marshal.ReadIntPtr(vt, 10 * IntPtr.Size));
        var hr = fn(adapter, out desc);
        return hr >= 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr self, uint adapter, out IntPtr ppAdapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr self, out DxgiAdapterDesc1 pDesc);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DxgiSampleDesc
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SwapChainDesc1
    {
        public uint Width;
        public uint Height;
        public int Format;
        public int Stereo;
        public DxgiSampleDesc SampleDesc;
        public uint BufferUsage;
        public uint BufferCount;
        public int Scaling;
        public int SwapEffect;
        public int AlphaMode;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DxgiRational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DxgiModeDesc
    {
        public uint Width;
        public uint Height;
        public DxgiRational RefreshRate;
        public int Format;
        public int ScanlineOrdering;
        public int Scaling;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SwapChainDesc
    {
        public DxgiModeDesc BufferDesc;
        public DxgiSampleDesc SampleDesc;
        public uint BufferUsage;
        public uint BufferCount;
        public IntPtr OutputWindow;
        public int Windowed; // BOOL
        public int SwapEffect;
        public uint Flags;
    }

    public static IntPtr ComQueryInterface(IntPtr unk, Guid iid)
    {
        if (unk == IntPtr.Zero)
            throw new InvalidOperationException("QueryInterface on null");
        var vt = Marshal.ReadIntPtr(unk);
        var qi = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(Marshal.ReadIntPtr(vt, 0));
        var hr = qi(unk, ref iid, out var ppv);
        if (hr < 0 || ppv == IntPtr.Zero)
            throw new InvalidOperationException($"QueryInterface {iid} failed: 0x{hr:X8}");
        return ppv;
    }

    public static bool TryComQueryInterface(IntPtr unk, Guid iid, out IntPtr ppv)
    {
        ppv = IntPtr.Zero;
        if (unk == IntPtr.Zero) return false;
        var vt = Marshal.ReadIntPtr(unk);
        var qi = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(Marshal.ReadIntPtr(vt, 0));
        var hr = qi(unk, ref iid, out ppv);
        return hr >= 0 && ppv != IntPtr.Zero;
    }

    public static IntPtr ComGetParent(IntPtr dxgiObject, Guid iid)
    {
        var vt = Marshal.ReadIntPtr(dxgiObject);
        // IDXGIObject::GetParent = slot 6
        var fn = Marshal.GetDelegateForFunctionPointer<GetParentDelegate>(Marshal.ReadIntPtr(vt, 6 * IntPtr.Size));
        var hr = fn(dxgiObject, ref iid, out var parent);
        if (hr < 0 || parent == IntPtr.Zero)
            throw new InvalidOperationException($"GetParent {iid} failed: 0x{hr:X8}");
        return parent;
    }

    public static void ComRelease(IntPtr unk)
    {
        if (unk == IntPtr.Zero) return;
        var vt = Marshal.ReadIntPtr(unk);
        var release = Marshal.GetDelegateForFunctionPointer<ReleaseDelegate>(Marshal.ReadIntPtr(vt, 2 * IntPtr.Size));
        release(unk);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int QueryInterfaceDelegate(IntPtr self, ref Guid riid, out IntPtr ppv);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReleaseDelegate(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetParentDelegate(IntPtr self, ref Guid riid, out IntPtr ppParent);

    /// <summary>
    /// Prefer factory from the D3D device (same DXGI stack). Fall back to CreateDXGIFactory2 / Factory1.
    /// </summary>
    public static IntPtr CreateFactoryForDevice(IntPtr d3dDevice, out bool isFactory2)
    {
        isFactory2 = false;

        // 1) Device → IDXGIDevice → Adapter → Factory2/Factory1 (MSDN recommended).
        if (TryComQueryInterface(d3dDevice, IidIdxgiDevice, out var dxgiDevice))
        {
            try
            {
                var adapter = ComGetParent(dxgiDevice, IidIdxgiAdapter);
                try
                {
                    // Prefer Factory2 from the adapter's parent; fall back to Factory1 (+ QI upgrade).
                    try
                    {
                        var factory2 = ComGetParent(adapter, IidIdxgiFactory2);
                        isFactory2 = true;
                        return factory2;
                    }
                    catch
                    {
                        var factory1 = ComGetParent(adapter, IidIdxgiFactory1);
                        if (TryComQueryInterface(factory1, IidIdxgiFactory2, out var upgraded))
                        {
                            ComRelease(factory1);
                            isFactory2 = true;
                            return upgraded;
                        }

                        isFactory2 = false;
                        return factory1;
                    }
                }
                finally
                {
                    ComRelease(adapter);
                }
            }
            finally
            {
                ComRelease(dxgiDevice);
            }
        }

        // 2) CreateDXGIFactory2(Factory2)
        var iid2 = IidIdxgiFactory2;
        var hr = CreateDXGIFactory2(0, ref iid2, out var factory2Direct);
        if (hr >= 0 && factory2Direct != IntPtr.Zero)
        {
            isFactory2 = true;
            return factory2Direct;
        }

        // 3) CreateDXGIFactory1(Factory2) — often works even when QI from Factory1 pointer fails due to bad marshaling paths
        hr = CreateDXGIFactory1(ref iid2, out factory2Direct);
        if (hr >= 0 && factory2Direct != IntPtr.Zero)
        {
            isFactory2 = true;
            return factory2Direct;
        }

        // 4) Factory1 only
        var iid1 = IidIdxgiFactory1;
        hr = CreateDXGIFactory1(ref iid1, out var factory1Only);
        if (hr < 0 || factory1Only == IntPtr.Zero)
            throw new InvalidOperationException($"CreateDXGIFactory1 failed: 0x{hr:X8}");
        isFactory2 = false;
        return factory1Only;
    }

    public static IntPtr CreateSwapChainForHwnd(IntPtr factory2, IntPtr device, IntPtr hwnd, ref SwapChainDesc1 desc)
    {
        var vt = Marshal.ReadIntPtr(factory2);
        // IDXGIFactory2::CreateSwapChainForHwnd = vtable index 15
        var fn = Marshal.GetDelegateForFunctionPointer<CreateSwapChainForHwndDelegate>(
            Marshal.ReadIntPtr(vt, 15 * IntPtr.Size));
        var hr = fn(factory2, device, hwnd, ref desc, IntPtr.Zero, IntPtr.Zero, out var swap);
        if (hr < 0 || swap == IntPtr.Zero)
            throw new InvalidOperationException($"CreateSwapChainForHwnd failed: 0x{hr:X8}");
        return swap;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateSwapChainForHwndDelegate(
        IntPtr self, IntPtr pDevice, IntPtr hWnd, ref SwapChainDesc1 pDesc,
        IntPtr pFullscreenDesc, IntPtr pRestrictToOutput, out IntPtr ppSwapChain);

    public static IntPtr CreateSwapChainLegacy(IntPtr factory, IntPtr device, ref SwapChainDesc desc)
    {
        var vt = Marshal.ReadIntPtr(factory);
        // IDXGIFactory::CreateSwapChain = vtable index 10
        var fn = Marshal.GetDelegateForFunctionPointer<CreateSwapChainDelegate>(
            Marshal.ReadIntPtr(vt, 10 * IntPtr.Size));
        var hr = fn(factory, device, ref desc, out var swap);
        if (hr < 0 || swap == IntPtr.Zero)
            throw new InvalidOperationException($"CreateSwapChain failed: 0x{hr:X8}");
        return swap;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateSwapChainDelegate(
        IntPtr self, IntPtr pDevice, ref SwapChainDesc pDesc, out IntPtr ppSwapChain);

    public static void MakeWindowAssociation(IntPtr factory, IntPtr hwnd, uint flags)
    {
        var vt = Marshal.ReadIntPtr(factory);
        // IDXGIFactory::MakeWindowAssociation = slot 8
        var fn = Marshal.GetDelegateForFunctionPointer<MakeWindowAssociationDelegate>(
            Marshal.ReadIntPtr(vt, 8 * IntPtr.Size));
        _ = fn(factory, hwnd, flags);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int MakeWindowAssociationDelegate(IntPtr self, IntPtr windowHandle, uint flags);

    public static IntPtr SwapChainGetBuffer(IntPtr swapChain, uint buffer)
    {
        var iid = IidId3d11Texture2D;
        var vt = Marshal.ReadIntPtr(swapChain);
        var fn = Marshal.GetDelegateForFunctionPointer<GetBufferDelegate>(Marshal.ReadIntPtr(vt, 9 * IntPtr.Size));
        var hr = fn(swapChain, buffer, ref iid, out var surface);
        if (hr < 0 || surface == IntPtr.Zero)
            throw new InvalidOperationException($"GetBuffer failed: 0x{hr:X8}");
        return surface;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetBufferDelegate(IntPtr self, uint buffer, ref Guid riid, out IntPtr ppSurface);

    public static int SwapChainPresent(IntPtr swapChain, uint syncInterval = 1, uint flags = 0)
    {
        var vt = Marshal.ReadIntPtr(swapChain);
        var fn = Marshal.GetDelegateForFunctionPointer<PresentDelegate>(Marshal.ReadIntPtr(vt, 8 * IntPtr.Size));
        return fn(swapChain, syncInterval, flags);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PresentDelegate(IntPtr self, uint syncInterval, uint flags);

    /// <summary>
    /// Enable ID3D11Multithread protection so the immediate context is safe across
    /// render / decoder / attach threads sharing one D3D11 device.
    /// </summary>
    public static void EnableMultithreadProtection(IntPtr d3dDevice)
    {
        if (d3dDevice == IntPtr.Zero) return;
        if (!TryComQueryInterface(d3dDevice, IidId3d11Multithread, out var mt))
            return;
        try
        {
            var vt = Marshal.ReadIntPtr(mt);
            // IUnknown(0-2) + Enter(3) + Leave(4) + SetMultithreadProtected(5)
            var fn = Marshal.GetDelegateForFunctionPointer<SetMultithreadProtectedDelegate>(
                Marshal.ReadIntPtr(vt, 5 * IntPtr.Size));
            _ = fn(mt, 1);
        }
        finally
        {
            ComRelease(mt);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetMultithreadProtectedDelegate(IntPtr self, int bEnable);

    public static void SwapChainResizeBuffers(IntPtr swapChain, uint width, uint height)
    {
        var vt = Marshal.ReadIntPtr(swapChain);
        var fn = Marshal.GetDelegateForFunctionPointer<ResizeBuffersDelegate>(Marshal.ReadIntPtr(vt, 13 * IntPtr.Size));
        var hr = fn(swapChain, 0, width, height, 0, 0);
        if (hr < 0)
            throw new InvalidOperationException($"ResizeBuffers failed: 0x{hr:X8}");
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ResizeBuffersDelegate(
        IntPtr self, uint bufferCount, uint width, uint height, int newFormat, uint flags);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Math.Max(1, Right - Left);
        public int Height => Math.Max(1, Bottom - Top);
    }
}
