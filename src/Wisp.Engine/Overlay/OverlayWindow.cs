using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Wisp.Engine.Native;
using Wisp.Engine.Rendering;

namespace Wisp.Engine.Overlay;

/// <summary>Physical-pixel description of one display.</summary>
public readonly record struct MonitorInfo(IntPtr Handle, Win32.RECT Bounds, float Scale, bool Primary, string Device);

/// <summary>
/// One transparent, click-through, never-activated topmost window covering a monitor, presenting
/// a premultiplied-alpha flip swap chain through DirectComposition. DWM composes it over the
/// desktop on the GPU; no pixels are copied on the CPU.
/// </summary>
public sealed class OverlayWindow : IDisposable
{
    public const string ClassName = "WispOverlayWindow";
    private static Win32.WndProc? _proc;
    private static bool _registered;

    public MonitorInfo Monitor { get; }
    public IntPtr Hwnd { get; }
    public IDXGISwapChain2 SwapChain { get; }
    public IntPtr FrameWaitable { get; }
    public ID2D1Bitmap1 Target { get; private set; }
    public int Width => Monitor.Bounds.Width;
    public int Height => Monitor.Bounds.Height;
    /// <summary>True when the last presented frame had visible content (so a clear frame is owed).</summary>
    public bool Dirty { get; set; }

    private readonly IDCompositionTarget _compTarget;
    private readonly IDCompositionVisual _visual;

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        switch (msg)
        {
            case Win32.WM_NCHITTEST: return new IntPtr(Win32.HTTRANSPARENT);
            case Win32.WM_MOUSEACTIVATE: return new IntPtr(Win32.MA_NOACTIVATE);
            case Win32.WM_DISPLAYCHANGE:
            case Win32.WM_DPICHANGED:
                DisplayChanged?.Invoke();
                return IntPtr.Zero;
        }
        return Win32.DefWindowProc(hwnd, msg, w, l);
    }

    /// <summary>Raised on the overlay thread when monitors or DPI change.</summary>
    public static event Action? DisplayChanged;

    private static void EnsureClass()
    {
        if (_registered) return;
        _proc = WndProc;
        var wc = new Win32.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<Win32.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = Win32.GetModuleHandle(null),
            lpszClassName = ClassName,
        };
        Win32.RegisterClassEx(ref wc);
        _registered = true;
    }

    public OverlayWindow(MonitorInfo monitor, GpuContext gpu, IDCompositionDevice dcomp)
    {
        EnsureClass();
        Monitor = monitor;
        var b = monitor.Bounds;
        const int ex = Win32.WS_EX_TOPMOST | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW
                       | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_NOREDIRECTIONBITMAP;
        Hwnd = Win32.CreateWindowEx(ex, ClassName, "Wisp overlay", Win32.WS_POPUP, b.Left, b.Top, b.Width, b.Height,
            IntPtr.Zero, IntPtr.Zero, Win32.GetModuleHandle(null), IntPtr.Zero);
        if (Hwnd == IntPtr.Zero) throw new InvalidOperationException("Could not create the overlay window (error " + Marshal.GetLastWin32Error() + ").");
        // A layered window must have its attributes set before it is shown; full alpha lets the
        // DirectComposition content decide transparency per pixel.
        Win32.SetLayeredWindowAttributes(Hwnd, 0, 255, Win32.LWA_ALPHA);

        var desc = new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, b.Width), Height = (uint)Math.Max(1, b.Height),
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
            Flags = SwapChainFlags.FrameLatencyWaitableObject,
        };
        using (var sc1 = gpu.DxgiFactory.CreateSwapChainForComposition(gpu.D3D, desc, null))
            SwapChain = sc1.QueryInterface<IDXGISwapChain2>();
        SwapChain.MaximumFrameLatency = 1;
        FrameWaitable = SwapChain.FrameLatencyWaitableObject;

        dcomp.CreateTargetForHwnd(Hwnd, true, out _compTarget).CheckError();
        _visual = dcomp.CreateVisual();
        _visual.SetContent(SwapChain);
        _compTarget.SetRoot(_visual);
        dcomp.Commit();

        Target = CreateTarget(gpu);
        Win32.ShowWindow(Hwnd, Win32.SW_SHOWNOACTIVATE);
        ReassertTopmost();
    }

    private ID2D1Bitmap1 CreateTarget(GpuContext gpu)
    {
        using var surface = SwapChain.GetBuffer<IDXGISurface>(0);
        return gpu.DC.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96,
            BitmapOptions.Target | BitmapOptions.CannotDraw));
    }

    /// <summary>Keeps the overlay above other topmost windows (the taskbar re-raises itself).</summary>
    public void ReassertTopmost() =>
        Win32.SetWindowPos(Hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

    public void Dispose()
    {
        Target.Dispose();
        _visual.Dispose();
        _compTarget.Dispose();
        SwapChain.Dispose();
        Win32.DestroyWindow(Hwnd);
    }
}
