using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Wisp.Engine.Core;

namespace Wisp.Controls;

/// <summary>
/// Saturation/value square + hue strip + hex field. Built in code so it stays a single,
/// self-contained control. Color is two-way bindable; ColorCommitted fires when a drag ends.
/// </summary>
public sealed class ColorPicker : Grid
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(Color), typeof(ColorPicker),
        new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((ColorPicker)d).OnColorChanged()));
    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public event Action? ColorCommitted;

    private float _h, _s = 1, _v = 1;
    private bool _internal;
    private readonly Border _sv, _hueBar;
    private readonly Canvas _svCanvas, _hueCanvas;
    private readonly Ellipse _svThumb;
    private readonly Border _hueThumb;
    private readonly TextBox _hex;
    private readonly Border _swatch;
    private bool _dragSv, _dragHue;

    private static readonly string[] Quick = { "#FFFFFF", "#FF5E5E", "#FF9F43", "#FFD93D", "#6BFF8A", "#3DFFD0", "#38C8FF", "#5B6CFF", "#8B7CFF", "#D45BFF", "#FF5EC8", "#1A1A1F" };

    public ColorPicker()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(140) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // saturation/value square
        _sv = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Cursor = Cursors.Cross };
        var svLayers = new Grid();
        svLayers.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        svLayers.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        _svCanvas = new Canvas();
        _svThumb = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.6 } };
        _svCanvas.Children.Add(_svThumb);
        svLayers.Children.Add(_svCanvas);
        _sv.Child = svLayers;
        _sv.MouseLeftButtonDown += (_, e) => { _dragSv = true; _sv.CaptureMouse(); PickSv(e.GetPosition(_sv)); };
        _sv.MouseMove += (_, e) => { if (_dragSv) PickSv(e.GetPosition(_sv)); };
        _sv.MouseLeftButtonUp += (_, _) => { _dragSv = false; _sv.ReleaseMouseCapture(); ColorCommitted?.Invoke(); };
        Children.Add(_sv);

        // hue strip
        var hueStops = new GradientStopCollection();
        for (int i = 0; i <= 6; i++) { var c = ColorF.FromHsv(i / 6f, 1, 1); hueStops.Add(new GradientStop(Color.FromRgb((byte)(c.R * 255), (byte)(c.G * 255), (byte)(c.B * 255)), i / 6.0)); }
        _hueBar = new Border { Height = 12, CornerRadius = new CornerRadius(6), Background = new LinearGradientBrush(hueStops, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Bottom };
        _hueCanvas = new Canvas();
        _hueThumb = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderBrush = Brushes.White, BorderThickness = new Thickness(2), IsHitTestVisible = false };
        Canvas.SetTop(_hueThumb, -1);
        _hueCanvas.Children.Add(_hueThumb);
        _hueBar.Child = _hueCanvas;
        _hueBar.MouseLeftButtonDown += (_, e) => { _dragHue = true; _hueBar.CaptureMouse(); PickHue(e.GetPosition(_hueBar)); };
        _hueBar.MouseMove += (_, e) => { if (_dragHue) PickHue(e.GetPosition(_hueBar)); };
        _hueBar.MouseLeftButtonUp += (_, _) => { _dragHue = false; _hueBar.ReleaseMouseCapture(); ColorCommitted?.Invoke(); };
        SetRow(_hueBar, 1);
        Children.Add(_hueBar);

        // swatch + hex
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _swatch = new Border { Width = 34, Height = 30, CornerRadius = new CornerRadius(7), BorderBrush = (Brush)FindRes("B.BorderStrong"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(_swatch, Dock.Left);
        row.Children.Add(_swatch);
        _hex = new TextBox { Height = 30, FontFamily = new FontFamily("Cascadia Mono, Consolas"), CharacterCasing = CharacterCasing.Upper, MaxLength = 7 };
        _hex.LostKeyboardFocus += (_, _) => ApplyHex();
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyHex(); Keyboard.ClearFocus(); } };
        row.Children.Add(_hex);
        SetRow(row, 2);
        Children.Add(row);

        // quick colours
        var quick = new UniformGrid { Columns = Quick.Length, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var hex in Quick)
        {
            var cf = ColorF.Hex(hex);
            var c = Color.FromRgb((byte)(cf.R * 255), (byte)(cf.G * 255), (byte)(cf.B * 255));
            var b = new Border { Height = 18, Margin = new Thickness(2), CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(c), Cursor = Cursors.Hand,
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(1), ToolTip = hex };
            b.MouseLeftButtonUp += (_, _) => { Color = c; ColorCommitted?.Invoke(); };
            quick.Children.Add(b);
        }
        SetRow(quick, 3);
        Children.Add(quick);

        SizeChanged += (_, _) => UpdateVisuals();
        OnColorChanged();
    }

    private object FindRes(string key) => Application.Current.TryFindResource(key) ?? Brushes.Gray;

    private void PickSv(Point p)
    {
        _s = (float)Math.Clamp(p.X / Math.Max(1, _sv.ActualWidth), 0, 1);
        _v = (float)(1 - Math.Clamp(p.Y / Math.Max(1, _sv.ActualHeight), 0, 1));
        Commit();
    }

    private void PickHue(Point p)
    {
        _h = (float)Math.Clamp(p.X / Math.Max(1, _hueBar.ActualWidth), 0, 0.9999);
        Commit();
    }

    private void Commit()
    {
        var c = ColorF.FromHsv(_h, _s, _v);
        _internal = true;
        Color = Color.FromRgb((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255));
        _internal = false;
        UpdateVisuals();
    }

    private void ApplyHex()
    {
        if (ColorF.TryParseHex(_hex.Text, out var cf))
        {
            Color = Color.FromRgb((byte)Math.Round(cf.R * 255), (byte)Math.Round(cf.G * 255), (byte)Math.Round(cf.B * 255));
            ColorCommitted?.Invoke();
        }
        else UpdateVisuals();
    }

    private void OnColorChanged()
    {
        if (!_internal)
        {
            var c = Color;
            new ColorF(c.R / 255f, c.G / 255f, c.B / 255f).ToHsv(out var h, out var s, out var v);
            // keep the hue when the colour is grey so dragging back to colour feels natural
            if (s > 0.001f && v > 0.001f) _h = h;
            _s = s; _v = v;
        }
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        var hue = ColorF.FromHsv(_h, 1, 1);
        _sv.Background = new SolidColorBrush(Color.FromRgb((byte)(hue.R * 255), (byte)(hue.G * 255), (byte)(hue.B * 255)));
        Canvas.SetLeft(_svThumb, _s * _sv.ActualWidth - 7);
        Canvas.SetTop(_svThumb, (1 - _v) * _sv.ActualHeight - 7);
        Canvas.SetLeft(_hueThumb, _h * _hueBar.ActualWidth - 7);
        _hueThumb.Background = _sv.Background;
        _swatch.Background = new SolidColorBrush(Color);
        if (!_hex.IsKeyboardFocused) _hex.Text = $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";
    }
}
