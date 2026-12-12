using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Wisp.Engine.Native;

namespace Wisp.Engine.Rendering;

/// <summary>
/// Converts the live system cursor (HCURSOR) into a Direct2D bitmap so effects such as Motion Blur
/// can draw true afterimages of whatever cursor shape is showing. Cached per handle.
/// </summary>
public sealed unsafe class CursorImageCache : IDisposable
{
    private readonly GpuContext _gpu;
    private readonly Dictionary<IntPtr, (ID2D1Bitmap1 bmp, Vector2 hotspot, Vector2 size)> _cache = new();

    public CursorImageCache(GpuContext gpu) { _gpu = gpu; }

    public bool TryGet(IntPtr hCursor, out ID2D1Bitmap1 bitmap, out Vector2 hotspot, out Vector2 size)
    {
        bitmap = null!; hotspot = default; size = default;
        if (hCursor == IntPtr.Zero) return false;
        if (_cache.TryGetValue(hCursor, out var e)) { (bitmap, hotspot, size) = e; return true; }
        if (_cache.Count > 32) Clear();
        if (!Convert(hCursor, out e)) return false;
        _cache[hCursor] = e;
        (bitmap, hotspot, size) = e;
        return true;
    }

    private bool Convert(IntPtr hCursor, out (ID2D1Bitmap1, Vector2, Vector2) result)
    {
        result = default;
        if (!Win32.GetIconInfo(hCursor, out var info)) return false;
        try
        {
            int w = Win32.GetSystemMetrics(13 /*SM_CXCURSOR*/), h = Win32.GetSystemMetrics(14 /*SM_CYCURSOR*/);
            if (w <= 0 || h <= 0) { w = 32; h = 32; }
            // Render the cursor twice, on black and on white, to recover true alpha even for
            // legacy monochrome/XOR cursors that carry no alpha channel.
            var onBlack = RenderOn(hCursor, w, h, 0x00000000);
            var onWhite = RenderOn(hCursor, w, h, 0x00FFFFFF);
            var px = new byte[w * h * 4];
            bool any = false;
            for (int i = 0; i < w * h; i++)
            {
                int o = i * 4;
                float a = 1f - (onWhite[o + 1] - onBlack[o + 1]) / 255f;
                a = Math.Clamp(a, 0f, 1f);
                byte A = (byte)MathF.Round(a * 255);
                px[o] = Math.Min(onBlack[o], A); px[o + 1] = Math.Min(onBlack[o + 1], A); px[o + 2] = Math.Min(onBlack[o + 2], A); px[o + 3] = A;
                if (A > 8) any = true;
            }
            if (!any) return false;
            ID2D1Bitmap1 bmp;
            fixed (byte* p = px)
                bmp = _gpu.DC.CreateBitmap(new SizeI(w, h), (IntPtr)p, (uint)(w * 4),
                    new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
            result = (bmp, new Vector2(info.xHotspot, info.yHotspot), new Vector2(w, h));
            return true;
        }
        finally
        {
            if (info.hbmMask != IntPtr.Zero) Win32.DeleteObject(info.hbmMask);
            if (info.hbmColor != IntPtr.Zero) Win32.DeleteObject(info.hbmColor);
        }
    }

    private static byte[] RenderOn(IntPtr hCursor, int w, int h, uint background)
    {
        var screen = Win32.GetDC(IntPtr.Zero);
        var dc = Win32.CreateCompatibleDC(screen);
        var bmi = new Win32.BITMAPINFOHEADER { biSize = sizeof(Win32.BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var dib = Win32.CreateDIBSection(dc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = Win32.SelectObject(dc, dib);
        var span = new Span<uint>((void*)bits, w * h);
        span.Fill(background);
        Win32.DrawIconEx(dc, 0, 0, hCursor, w, h, 0, IntPtr.Zero, Win32.DI_NORMAL);
        var result = new byte[w * h * 4];
        new Span<byte>((void*)bits, w * h * 4).CopyTo(result);
        Win32.SelectObject(dc, old);
        Win32.DeleteObject(dib);
        Win32.DeleteDC(dc);
        Win32.ReleaseDC(IntPtr.Zero, screen);
        return result;
    }

    public void Clear()
    {
        foreach (var e in _cache.Values) e.bmp.Dispose();
        _cache.Clear();
    }

    public void Dispose() => Clear();
}
