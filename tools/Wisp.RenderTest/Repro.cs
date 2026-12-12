using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Mathematics;
using Wisp.Engine;
using Wisp.Engine.Input;
using Wisp.Engine.Model;
using Wisp.Engine.Rendering;

static class Repro
{
    [DllImport("user32")] static extern IntPtr LoadCursor(IntPtr i, int id);
    public static void Run(string outDir, EffectFamily fam, int tw, int th, float bigW)
    {
        using var gpu = new GpuContext();
        var scene = new EffectScene(gpu);
        scene.SetOptions(new EngineOptions { Quality = QualityMode.Quality });
        scene.SetComposition(new CompositionConfig { Layers = { EffectCatalog.Get(fam).CreateLayer() } });
        var cache = new CursorImageCache(gpu);
        cache.TryGet(LoadCursor(IntPtr.Zero, 32512), out var cb, out var hot, out var cs);
        var big = gpu.CreateTargetBitmap((int)bigW, 400);   // forces a large scratch like a 4K monitor would
        var target = gpu.CreateTargetBitmap(tw, th);
        var empty = new List<InputEvent>();
        for (int f = 0; f < 90; f++)
        {
            double t = f / 60.0;
            var p = new Vector2(tw / 2 + 300 * (float)Math.Sin(t * 3), th / 2 + 200 * (float)Math.Sin(t * 6));
            scene.Update(t, new List<CursorSample> { new(p, t) }, p, true, empty);
            foreach (var (tg, w, h) in new[] { (big, (int)bigW, 400), (target, tw, th) })
            {
                gpu.DC.Target = tg; gpu.DC.BeginDraw(); gpu.DC.Clear(new Color4(0.1f, 0.1f, 0.12f, 1));
                scene.Render(tg, new System.Drawing.RectangleF(0, 0, w, h), cb, hot, cs);
                gpu.DC.EndDraw();
            }
        }
        gpu.DC.Target = null;
        var staging = gpu.DC.CreateBitmap(new SizeI(tw, th), IntPtr.Zero, 0, new Vortice.Direct2D1.BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, Vortice.Direct2D1.BitmapOptions.CpuRead | Vortice.Direct2D1.BitmapOptions.CannotDraw));
        staging.CopyFromBitmap(target);
        var map = staging.Map(Vortice.Direct2D1.MapOptions.Read);
        var px = new byte[tw * th * 4];
        for (int y = 0; y < th; y++) Marshal.Copy(map.Bits + y * (int)map.Pitch, px, y * tw * 4, tw * 4);
        staging.Unmap();
        Png.Write(Path.Combine(outDir, $"repro-{fam}-{bigW}.png"), px, tw, th);
    }
}
