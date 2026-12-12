using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wisp.Data;
using Wisp.Engine.Core;
using Wisp.Engine.Model;
using Wisp.Engine.Preview;

namespace Wisp.Services;

/// <summary>
/// Renders still thumbnails of compositions with the real engine (simulated along the demo path),
/// lazily and one per dispatcher idle slot so the UI never stalls. Results are cached by content.
/// </summary>
public sealed class ThumbnailService
{
    public static ThumbnailService Instance { get; } = new();

    public const int PixelWidth = 480, PixelHeight = 288;
    private readonly Dictionary<string, BitmapSource> _cache = new();
    private readonly Dictionary<string, List<Action<BitmapSource>>> _waiting = new();
    private readonly Queue<(string key, CompositionConfig comp, bool light)> _queue = new();
    private PreviewRenderer? _renderer;
    private bool _pumping;
    private byte[]? _pixels;

    public static bool PrefersLight(CompositionConfig c) =>
        c.Layers.Count > 0 && c.Layers.All(l => EffectCatalog.Get(l.Family).PrefersLightBackground);

    public static Color SurfaceFor(CompositionConfig c) =>
        PrefersLight(c) ? Color.FromRgb(0xEC, 0xEA, 0xE4) : Color.FromRgb(0x10, 0x11, 0x14);

    private static string KeyOf(CompositionConfig c) => JsonSerializer.Serialize(c.Layers.Select(l => new { l.Family, l.Enabled, l.Opacity, l.Blend, l.Values, Stops = l.Palette.Stops.Select(s => (s.Position, s.Color)) }));

    /// <summary>Returns a cached thumbnail now, or null and calls <paramref name="ready"/> when it is rendered.</summary>
    public BitmapSource? Get(CompositionConfig composition, Action<BitmapSource> ready)
    {
        string key = KeyOf(composition);
        if (_cache.TryGetValue(key, out var bmp)) return bmp;
        if (_waiting.TryGetValue(key, out var list)) { list.Add(ready); return null; }
        _waiting[key] = new List<Action<BitmapSource>> { ready };
        _queue.Enqueue((key, composition.Clone(), PrefersLight(composition)));
        Pump();
        return null;
    }

    public BitmapSource? Get(Preset preset, Action<BitmapSource> ready) => Get(preset.Composition, ready);

    private void Pump()
    {
        if (_pumping) return;
        _pumping = true;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, RenderNext);
    }

    private void RenderNext()
    {
        _pumping = false;
        if (_queue.Count == 0) { ReleaseLater(); return; }
        var (key, comp, light) = _queue.Dequeue();
        BitmapSource? bmp = null;
        try { bmp = Render(comp, light); }
        catch (Exception ex) { Log.Write("Thumbnail failed: " + ex.Message); }
        if (bmp != null)
        {
            _cache[key] = bmp;
            if (_waiting.Remove(key, out var callbacks)) foreach (var cb in callbacks) cb(bmp);
        }
        else _waiting.Remove(key);
        if (_queue.Count > 0) Pump(); else ReleaseLater();
    }

    private unsafe BitmapSource Render(CompositionConfig comp, bool light)
    {
        _renderer ??= new PreviewRenderer(PixelWidth, PixelHeight) { DrawCursor = true, AutopilotSpeed = 2.0f };
        _renderer.Background = light ? ColorF.Hex("#ECEAE4") : ColorF.Hex("#101114");
        var opts = AppState.Current.Settings.Engine.Clone();
        opts.Quality = QualityMode.Quality;
        opts.Interactions.IdleAnimation = false;
        _renderer.SetOptions(opts);
        _renderer.SetComposition(comp);
        _renderer.Prewarm(1.9);
        _pixels ??= new byte[PixelWidth * PixelHeight * 4];
        fixed (byte* p = _pixels) _renderer.RenderImmediate((IntPtr)p, PixelWidth * 4);
        var bmp = BitmapSource.Create(PixelWidth, PixelHeight, 96, 96, PixelFormats.Pbgra32, null, _pixels, PixelWidth * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Drops cached stills (called when the window closes to the tray).</summary>
    public void Clear()
    {
        _cache.Clear();
        _queue.Clear();
        _waiting.Clear();
        _renderer?.Dispose(); _renderer = null;
    }

    private DispatcherTimer? _releaseTimer;
    /// <summary>Frees the offscreen renderer a little after the queue drains.</summary>
    private void ReleaseLater()
    {
        _releaseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _releaseTimer.Tick -= OnRelease;
        _releaseTimer.Tick += OnRelease;
        _releaseTimer.Stop(); _releaseTimer.Start();
    }

    private void OnRelease(object? s, EventArgs e)
    {
        _releaseTimer!.Stop();
        if (_queue.Count > 0) return;
        _renderer?.Dispose(); _renderer = null;
    }
}
