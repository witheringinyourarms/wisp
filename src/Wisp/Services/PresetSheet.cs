using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wisp.Data;
using Wisp.Engine.Core;
using Wisp.Engine.Model;
using Wisp.Engine.Preview;

namespace Wisp.Services;

/// <summary>Developer aid (--render-presets &lt;file.png&gt;): renders every preset onto one labelled contact sheet.</summary>
public static class PresetSheet
{
    public static unsafe void Render(string path)
    {
        const int tw = 320, th = 200, cols = 6;
        var presets = PresetLibrary.BuiltIns.Concat(AppState.Current.Presets.User).ToList();
        int rows = (presets.Count + cols - 1) / cols;
        var visual = new DrawingVisual();
        using var renderer = new PreviewRenderer(tw, th) { AutopilotSpeed = 2.0f };
        var pixels = new byte[tw * th * 4];
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(8, 8, 10)), null, new Rect(0, 0, cols * tw, rows * (th + 24)));
            for (int i = 0; i < presets.Count; i++)
            {
                var p = presets[i];
                bool light = ThumbnailService.PrefersLight(p.Composition);
                renderer.Background = light ? ColorF.Hex("#ECEAE4") : ColorF.Hex("#101114");
                var o = new EngineOptions { Quality = QualityMode.Quality };
                o.Interactions.IdleAnimation = false;
                renderer.SetOptions(o);
                renderer.SetComposition(p.Composition);
                renderer.Prewarm(1.9);
                fixed (byte* px = pixels) renderer.RenderImmediate((IntPtr)px, tw * 4);
                var bmp = BitmapSource.Create(tw, th, 96, 96, PixelFormats.Pbgra32, null, pixels, tw * 4);
                int cx = i % cols, cy = i / cols;
                dc.DrawImage(bmp, new Rect(cx * tw, cy * (th + 24), tw - 2, th));
                var text = new FormattedText($"{i + 1}. {p.Name} · {p.FamilySummary}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, Brushes.White, 1.0);
                dc.DrawText(text, new Point(cx * tw + 6, cy * (th + 24) + th + 4));
            }
        }
        var rtb = new RenderTargetBitmap(cols * tw, rows * (th + 24), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
