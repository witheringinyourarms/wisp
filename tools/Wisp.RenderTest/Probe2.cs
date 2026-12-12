using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Mathematics;
using Wisp.Engine.Rendering;

static class Probe2
{
    public static void Run(string outDir)
    {
        using var gpu = new GpuContext();
        var target = gpu.CreateTargetBitmap(400, 200);
        var scratch = gpu.CreateTargetBitmap(400, 200);
        var rc = new RenderContext(gpu);
        var dc = gpu.DC;
        var tint = new Color4(0.9f, 0.6f, 0.2f, 0.6f); // straight colour, as the sprite batch expects
        // 1) into scratch, then composite with an identity-ish colour matrix
        dc.Target = scratch; dc.BeginDraw(); dc.Clear(new Color4(0, 0, 0, 0));
        rc.BeginTarget(new System.Drawing.RectangleF(0, 0, 400, 200));
        rc.Sprite(Tex.Glow, new Vector2(300, 100), 120, tint, 0, 1, false);
        rc.Flush();
        dc.EndDraw();
        dc.Target = target; dc.BeginDraw(); dc.Clear(new Color4(0.06f, 0.06f, 0.08f, 1));
        // 2) directly onto the target
        rc.BeginTarget(new System.Drawing.RectangleF(0, 0, 400, 200));
        rc.Sprite(Tex.Glow, new Vector2(100, 100), 120, tint, 0, 1, false);
        rc.Flush();
        using var cm = new ColorMatrix(dc) { AlphaMode = ColorMatrixAlphaMode.Straight };
        cm.Matrix = new Matrix5x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0.15f, 0, 0, 0, 0);
        cm.SetInput(0, scratch, true);
        dc.DrawImage(cm.Output, InterpolationMode.Linear, CompositeMode.SourceOver);
        dc.EndDraw();
        var staging = dc.CreateBitmap(new SizeI(400, 200), IntPtr.Zero, 0, new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        staging.CopyFromBitmap(target);
        var map = staging.Map(MapOptions.Read);
        var px = new byte[400 * 200 * 4];
        for (int y = 0; y < 200; y++) Marshal.Copy(map.Bits + y * (int)map.Pitch, px, y * 1600, 1600);
        staging.Unmap();
        int o1 = (100 * 400 + 100) * 4, o2 = (100 * 400 + 300) * 4;
        Console.WriteLine($"direct centre BGRA = {px[o1]},{px[o1 + 1]},{px[o1 + 2]},{px[o1 + 3]}");
        Console.WriteLine($"via scratch centre BGRA = {px[o2]},{px[o2 + 1]},{px[o2 + 2]},{px[o2 + 3]}");
        Png.Write(Path.Combine(outDir, "probe2.png"), px, 400, 200);
    }
}
