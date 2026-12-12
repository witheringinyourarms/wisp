using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Mathematics;
using Wisp.Engine.Core;
using Wisp.Engine.Rendering;

static class Probe
{
    public static void Run(string outDir)
    {
        using var gpu = new GpuContext();
        var target = gpu.CreateTargetBitmap(400, 300);
        var rc = new RenderContext(gpu);
        var dc = gpu.DC;
        dc.Target = target;
        dc.BeginDraw();
        dc.Clear(new Color4(0.1f, 0.1f, 0.1f, 1));
        rc.BeginTarget(new System.Drawing.RectangleF(0, 0, 400, 300));
        rc.Sprite(Tex.Disc, new Vector2(100, 100), 20, new Color4(1, 0, 0, 1));
        rc.Sprite(Tex.Disc, new Vector2(300, 200), 20, new Color4(0, 1, 0, 1));
        rc.Sprite(Tex.Disc, new Vector2(300, 50), 40, new Color4(0, 0, 1, 1));
        rc.Sprite(Tex.Streak, new Vector2(120, 220), 8, new Color4(1, 0.8f, 0.4f, 1), 0.5f, 3, true);
        rc.Sprite(Tex.Streak, new Vector2(250, 220), 40, new Color4(1, 0.8f, 0.4f, 1), 0, 3, true);
        rc.Sprite(Tex.Smoke, new Vector2(330, 120), 60, new Color4(1, 0.6f, 0.2f, 1), 0, 1, true);
        rc.Flush();
        rc.Line(new Vector2(10, 290), new Vector2(390, 290), 2, ColorF.White, 1);
        dc.EndDraw();
        var staging = dc.CreateBitmap(new SizeI(400, 300), IntPtr.Zero, 0, new Vortice.Direct2D1.BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, Vortice.Direct2D1.BitmapOptions.CpuRead | Vortice.Direct2D1.BitmapOptions.CannotDraw));
        staging.CopyFromBitmap(target);
        var map = staging.Map(Vortice.Direct2D1.MapOptions.Read);
        var px = new byte[400 * 300 * 4];
        for (int y = 0; y < 300; y++) Marshal.Copy(map.Bits + y * (int)map.Pitch, px, y * 1600, 1600);
        staging.Unmap();
        Png.Write(Path.Combine(outDir, "probe.png"), px, 400, 300);
    }
}
