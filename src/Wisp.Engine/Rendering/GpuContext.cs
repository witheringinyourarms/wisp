using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using DWriteFactory = Vortice.DirectWrite.IDWriteFactory;

namespace Wisp.Engine.Rendering;

/// <summary>
/// One Direct3D 11 + Direct2D device pair. Owned by a single thread (the overlay thread
/// or the UI thread for previews). Falls back to WARP when no hardware device exists.
/// </summary>
public sealed class GpuContext : IDisposable
{
    public ID3D11Device D3D { get; }
    public IDXGIDevice Dxgi { get; }
    public IDXGIFactory2 DxgiFactory { get; }
    public ID2D1Factory1 D2DFactory { get; }
    public ID2D1Device D2D { get; }
    public ID2D1DeviceContext3 DC { get; }
    public DWriteFactory DWrite { get; }
    public bool IsWarp { get; }
    public string AdapterName { get; }

    public TextureLibrary Textures { get; }
    public ID2D1SolidColorBrush Brush { get; }
    public ID2D1StrokeStyle RoundStroke { get; }

    public GpuContext()
    {
        var levels = new[] { Vortice.Direct3D.FeatureLevel.Level_11_1, Vortice.Direct3D.FeatureLevel.Level_11_0, Vortice.Direct3D.FeatureLevel.Level_10_1, Vortice.Direct3D.FeatureLevel.Level_10_0, Vortice.Direct3D.FeatureLevel.Level_9_3 };
        ID3D11Device? device = null;
        var flags = DeviceCreationFlags.BgraSupport;
        if (D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, flags, levels, out device).Failure || device is null)
        {
            D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, flags, levels, out device).CheckError();
            IsWarp = true;
        }
        D3D = device!;
        Dxgi = D3D.QueryInterface<IDXGIDevice>();
        using (var adapter = Dxgi.GetAdapter())
        {
            AdapterName = adapter.Description.Description;
            DxgiFactory = adapter.GetParent<IDXGIFactory2>();
        }

        D2DFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.SingleThreaded, DebugLevel.None);
        D2D = D2DFactory.CreateDevice(Dxgi);
        using (var dc = D2D.CreateDeviceContext(DeviceContextOptions.None))
            DC = dc.QueryInterface<ID2D1DeviceContext3>();
        DC.UnitMode = UnitMode.Pixels;
        DWrite = Vortice.DirectWrite.DWrite.DWriteCreateFactory<DWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);

        Brush = DC.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1, 1, 1, 1));
        RoundStroke = D2DFactory.CreateStrokeStyle(new StrokeStyleProperties1
        {
            StartCap = CapStyle.Round, EndCap = CapStyle.Round, DashCap = CapStyle.Round,
            LineJoin = LineJoin.Round, TransformType = StrokeTransformType.Normal,
        });
        Textures = new TextureLibrary(this);
    }

    /// <summary>Creates a GPU bitmap usable as a render target and effect input.</summary>
    public ID2D1Bitmap1 CreateTargetBitmap(int width, int height) =>
        DC.CreateBitmap(new Vortice.Mathematics.SizeI(Math.Max(1, width), Math.Max(1, height)), IntPtr.Zero, 0,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));

    public bool IsDeviceLost => D3D.DeviceRemovedReason.Failure;

    /// <summary>Returns cached driver and Direct2D memory while the app is idle (recommended for background apps).</summary>
    public void TrimMemory()
    {
        D2D.ClearResources(0);
        using var ctx = D3D.ImmediateContext;
        ctx.ClearState();
        ctx.Flush();
        using var d3 = Dxgi.QueryInterfaceOrNull<IDXGIDevice3>();
        d3?.Trim();
    }

    public void Dispose()
    {
        Textures.Dispose();
        RoundStroke.Dispose();
        Brush.Dispose();
        DWrite.Dispose();
        DC.Dispose();
        D2D.Dispose();
        D2DFactory.Dispose();
        DxgiFactory.Dispose();
        Dxgi.Dispose();
        D3D.Dispose();
    }
}
