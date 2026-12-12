using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wisp.Engine.Core;
using Wisp.Engine.Input;
using Wisp.Engine.Model;
using Wisp.Engine.Preview;
using Wisp.Services;

namespace Wisp.Controls;

/// <summary>
/// Renders the real effect engine inside the UI. Hover to draw with your own cursor; when the
/// pointer is elsewhere a scripted path demonstrates the effect. Only renders while visible.
/// </summary>
public sealed class EffectPreview : FrameworkElement
{
    public static readonly DependencyProperty CompositionProperty = DependencyProperty.Register(nameof(Composition), typeof(CompositionConfig), typeof(EffectPreview),
        new PropertyMetadata(null, (d, e) => ((EffectPreview)d).OnCompositionChanged()));
    public static readonly DependencyProperty IsLiveProperty = DependencyProperty.Register(nameof(IsLive), typeof(bool), typeof(EffectPreview),
        new PropertyMetadata(true, (d, e) => ((EffectPreview)d).UpdateRunning()));
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(nameof(Surface), typeof(Color), typeof(EffectPreview),
        new PropertyMetadata(Color.FromRgb(0x10, 0x11, 0x14), (d, e) => ((EffectPreview)d).ApplySurface()));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(EffectPreview),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.Register(nameof(Interactive), typeof(bool), typeof(EffectPreview), new PropertyMetadata(true));
    public static readonly DependencyProperty AutoBurstsProperty = DependencyProperty.Register(nameof(AutoBursts), typeof(bool), typeof(EffectPreview),
        new PropertyMetadata(true, (d, e) => { var p = (EffectPreview)d; if (p._renderer != null) p._renderer.AutoBursts = (bool)e.NewValue; }));
    public static readonly DependencyProperty AutopilotSpeedProperty = DependencyProperty.Register(nameof(AutopilotSpeed), typeof(double), typeof(EffectPreview),
        new PropertyMetadata(2.4, (d, e) => { var p = (EffectPreview)d; if (p._renderer != null) p._renderer.AutopilotSpeed = (float)(double)e.NewValue; }));

    /// <summary>Seconds of demo motion to simulate before the first frame, so a card's live preview
    /// continues seamlessly from its still thumbnail.</summary>
    public static readonly DependencyProperty PrewarmSecondsProperty = DependencyProperty.Register(nameof(PrewarmSeconds), typeof(double), typeof(EffectPreview), new PropertyMetadata(0.0));
    public double PrewarmSeconds { get => (double)GetValue(PrewarmSecondsProperty); set => SetValue(PrewarmSecondsProperty, value); }

    public CompositionConfig? Composition { get => (CompositionConfig?)GetValue(CompositionProperty); set => SetValue(CompositionProperty, value); }
    public bool IsLive { get => (bool)GetValue(IsLiveProperty); set => SetValue(IsLiveProperty, value); }
    public Color Surface { get => (Color)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public bool Interactive { get => (bool)GetValue(InteractiveProperty); set => SetValue(InteractiveProperty, value); }
    public bool AutoBursts { get => (bool)GetValue(AutoBurstsProperty); set => SetValue(AutoBurstsProperty, value); }
    public double AutopilotSpeed { get => (double)GetValue(AutopilotSpeedProperty); set => SetValue(AutopilotSpeedProperty, value); }

    /// <summary>Particle count of the preview scene (for diagnostics).</summary>
    public int ParticleCount => _renderer?.ParticleCount ?? 0;

    private PreviewRenderer? _renderer;
    private WriteableBitmap? _bitmap;
    private bool _hooked, _hasFrame;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _scale = 1;
    private TimeSpan _lastRenderingTime;
    private double _timeOffset;
    private double Now => _clock.Elapsed.TotalSeconds + _timeOffset;

    public EffectPreview()
    {
        Loaded += (_, _) => UpdateRunning();
        Unloaded += (_, _) => { Unhook(); ReleaseRenderer(); };
        IsVisibleChanged += (_, _) => UpdateRunning();
        SizeChanged += (_, _) => Resize();
        Focusable = false;
        ClipToBounds = true;
    }

    private bool ShouldRun => IsLive && IsVisible && IsLoaded && ActualWidth > 4 && ActualHeight > 4;

    private void UpdateRunning()
    {
        if (ShouldRun)
        {
            EnsureRenderer();
            Hook();
        }
        else
        {
            Unhook();
            if (!IsLive) ReleaseRenderer();
        }
    }

    private void Hook()
    {
        if (_hooked) return;
        CompositionTarget.Rendering += OnRendering;
        AppState.Current.CompositionChanged += OnAppChanged;
        _hooked = true;
    }

    private void Unhook()
    {
        if (!_hooked) return;
        CompositionTarget.Rendering -= OnRendering;
        AppState.Current.CompositionChanged -= OnAppChanged;
        _hooked = false;
    }

    private void OnAppChanged(object? source) => _renderer?.SetOptions(PreviewOptions());

    private static EngineOptions PreviewOptions()
    {
        var o = AppState.Current.Settings.Engine.Clone();
        // previews should always demonstrate the effect; idle orbit and hide rules belong to the desktop
        o.HideWhenCursorHidden = false;
        o.LatencyCompensation = false;
        if (o.Quality == QualityMode.Performance) o.Quality = QualityMode.Balanced;
        return o;
    }

    private void EnsureRenderer()
    {
        if (_renderer != null) return;
        var (w, h) = PixelSize();
        try
        {
            _renderer = new PreviewRenderer(w, h) { AutoBursts = AutoBursts, AutopilotSpeed = (float)AutopilotSpeed };
        }
        catch (Exception ex)
        {
            Log.Write("Preview renderer failed: " + ex.Message);
            return;
        }
        _renderer.Scale = (float)_scale;
        _renderer.SetOptions(PreviewOptions());
        if (Composition != null) _renderer.SetComposition(Composition);
        ApplySurface();
        AllocateBitmap(w, h);
        if (PrewarmSeconds > 0)
        {
            _renderer.Prewarm(PrewarmSeconds);
            _timeOffset = PrewarmSeconds - _clock.Elapsed.TotalSeconds;
        }
    }

    private void ReleaseRenderer()
    {
        _renderer?.Dispose();
        _renderer = null;
        _bitmap = null;
        _hasFrame = false;
        InvalidateVisual();
    }

    private (int w, int h) PixelSize()
    {
        var src = PresentationSource.FromVisual(this);
        _scale = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        return (Math.Max(8, (int)Math.Round(ActualWidth * _scale)), Math.Max(8, (int)Math.Round(ActualHeight * _scale)));
    }

    private void Resize()
    {
        if (_renderer == null) { UpdateRunning(); return; }
        var (w, h) = PixelSize();
        if (w == _renderer.Width && h == _renderer.Height) return;
        _renderer.Resize(w, h);
        _renderer.Scale = (float)_scale;
        AllocateBitmap(w, h);
    }

    private void AllocateBitmap(int w, int h)
    {
        _bitmap = new WriteableBitmap(w, h, 96 * _scale, 96 * _scale, PixelFormats.Pbgra32, null);
        _hasFrame = false;
    }

    private void ApplySurface()
    {
        if (_renderer == null) return;
        var c = Surface;
        _renderer.Background = new ColorF(c.R / 255f, c.G / 255f, c.B / 255f);
    }

    private void OnCompositionChanged()
    {
        if (_renderer != null && Composition != null) _renderer.SetComposition(Composition);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_renderer == null || _bitmap == null) return;
        // CompositionTarget.Rendering can fire more than once per frame; render once per frame time
        if (e is RenderingEventArgs re)
        {
            if (re.RenderingTime == _lastRenderingTime) return;
            _lastRenderingTime = re.RenderingTime;
        }
        _renderer.Step(Now);
        _bitmap.Lock();
        bool wrote;
        try { wrote = _renderer.Render(_bitmap.BackBuffer, _bitmap.BackBufferStride); }
        finally
        {
            _bitmap.AddDirtyRect(new Int32Rect(0, 0, _bitmap.PixelWidth, _bitmap.PixelHeight));
            _bitmap.Unlock();
        }
        if (wrote && !_hasFrame) { _hasFrame = true; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var rect = new Rect(0, 0, ActualWidth, ActualHeight);
        var clip = new RectangleGeometry(rect, CornerRadius, CornerRadius);
        dc.PushClip(clip);
        dc.DrawRectangle(new SolidColorBrush(Surface), null, rect);
        if (_bitmap != null && _hasFrame) dc.DrawImage(_bitmap, rect);
        dc.Pop();
    }

    // ---------- pointer input ----------
    private Vector2 ToPixels(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return new Vector2((float)(p.X * _scale), (float)(p.Y * _scale));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Interactive) _renderer?.SetPointer(ToPixels(e), true, Now);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _renderer?.SetPointer(ToPixels(e), false, Now);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Interactive || _renderer == null) return;
        var kind = e.ChangedButton switch
        {
            MouseButton.Right => BurstKind.RightClick,
            MouseButton.Middle => BurstKind.MiddleClick,
            _ => e.ClickCount >= 2 ? BurstKind.DoubleClick : BurstKind.Click,
        };
        var inter = AppState.Current.Settings.Engine.Interactions;
        bool allowed = kind switch
        {
            BurstKind.RightClick => inter.RightClickReaction,
            BurstKind.DoubleClick => inter.DoubleClickReaction,
            _ => inter.ClickBursts,
        };
        if (allowed) _renderer.PointerBurst(kind, ToPixels(e), Now);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Interactive || _renderer == null || !AppState.Current.Settings.Engine.Interactions.WheelReaction) return;
        _renderer.PointerBurst(e.Delta > 0 ? BurstKind.WheelUp : BurstKind.WheelDown, ToPixels(e), Now);
        e.Handled = false;
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) =>
        new PointHitTestResult(this, p.HitPoint); // whole surface is interactive
}
