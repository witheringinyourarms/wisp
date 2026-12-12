using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Wisp.Engine.Core;
using Wisp.Engine.Model;
using GradientStop = Wisp.Engine.Model.GradientStop;

namespace Wisp.Controls;

/// <summary>
/// Edits an engine <see cref="Gradient"/>: drag stops along the bar, click the bar to add a stop,
/// pick a stop's colour below, delete with the button or the Delete key. Every change publishes a
/// fresh Gradient instance (the engine treats palettes as immutable snapshots).
/// </summary>
public sealed class GradientEditor : StackPanel
{
    public static readonly DependencyProperty GradientProperty = DependencyProperty.Register(nameof(Gradient), typeof(Gradient), typeof(GradientEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((GradientEditor)d).OnGradientChanged()));
    public Gradient? Gradient { get => (Gradient?)GetValue(GradientProperty); set => SetValue(GradientProperty, value); }

    /// <summary>Raised when an edit is finished (drag released, colour chosen): good moment for an undo snapshot.</summary>
    public event Action? EditCommitted;

    private readonly Border _bar;
    private readonly Canvas _stopsCanvas;
    private readonly ColorPicker _picker;
    private readonly Button _delete;
    private readonly TextBlock _stopLabel;
    private List<GradientStop> _stops = new();
    private int _selected;
    private int _dragging = -1;
    private bool _publishing;

    public GradientEditor()
    {
        Focusable = true;
        FocusVisualStyle = null;

        var barHost = new Grid { Height = 46, Margin = new Thickness(0, 0, 0, 6) };
        _bar = new Border { Height = 24, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand,
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1), ToolTip = "Click to add a colour stop" };
        _bar.MouseLeftButtonDown += OnBarClick;
        _stopsCanvas = new Canvas { Margin = new Thickness(0, 22, 0, 0) };
        barHost.Children.Add(_bar);
        barHost.Children.Add(_stopsCanvas);
        barHost.SizeChanged += (_, _) => LayoutStops();
        Children.Add(barHost);

        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _stopLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        _stopLabel.SetResourceReference(TextBlock.ForegroundProperty, "B.TextTertiary");
        _delete = MakeTool("I.Trash", "Remove stop", (_, _) => DeleteSelected());
        var reverse = MakeTool("I.Reset", "Reverse gradient", (_, _) => Reverse());
        var even = MakeTool("I.Customize", "Space stops evenly", (_, _) => Distribute());
        DockPanel.SetDock(_delete, Dock.Right); DockPanel.SetDock(reverse, Dock.Right); DockPanel.SetDock(even, Dock.Right);
        tools.Children.Add(_delete); tools.Children.Add(reverse); tools.Children.Add(even); tools.Children.Add(_stopLabel);
        Children.Add(tools);

        _picker = new ColorPicker();
        _picker.ColorCommitted += () => EditCommitted?.Invoke();
        _picker.SetBinding(ColorPicker.ColorProperty, new System.Windows.Data.Binding(nameof(ColorPicker.Color)) { Source = this, Path = new PropertyPath("PickerColor"), Mode = System.Windows.Data.BindingMode.TwoWay });
        Children.Add(_picker);

        KeyDown += (_, e) => { if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; } };
    }

    private Button MakeTool(string icon, string tip, RoutedEventHandler click)
    {
        var b = new Button { ToolTip = tip, Width = 28, Height = 28, Margin = new Thickness(2, 0, 0, 0) };
        b.SetResourceReference(StyleProperty, "Btn.Icon");
        var ic = new Icon { Width = 15, Height = 15 };
        ic.SetResourceReference(Icon.DataProperty, icon);
        b.Content = ic;
        b.Click += click;
        return b;
    }

    // Bridge property so the picker can bind two-way to the selected stop's colour.
    public static readonly DependencyProperty PickerColorProperty = DependencyProperty.Register("PickerColor", typeof(Color), typeof(GradientEditor),
        new PropertyMetadata(Colors.White, (d, e) => ((GradientEditor)d).OnPickerColor((Color)e.NewValue)));

    private void OnPickerColor(Color c)
    {
        if (_publishing || _selected < 0 || _selected >= _stops.Count) return;
        string hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        if (string.Equals(_stops[_selected].Color, hex, StringComparison.OrdinalIgnoreCase)) return;
        _stops[_selected].Color = hex;
        Publish();
    }

    private void OnGradientChanged()
    {
        if (_publishing) return;
        _stops = Gradient?.Stops.OrderBy(s => s.Position).Select(s => new GradientStop(s.Position, s.Color)).ToList() ?? new();
        if (_stops.Count == 0) _stops.Add(new GradientStop(0, "#FFFFFF"));
        _selected = Math.Clamp(_selected, 0, _stops.Count - 1);
        Refresh();
    }

    private void Publish()
    {
        _publishing = true;
        var g = new Gradient { Stops = _stops.Select(s => new GradientStop(s.Position, s.Color)).ToList() };
        if (g.Stops.Count == 1) g.Stops.Add(new GradientStop(1, g.Stops[0].Color));
        Gradient = g;
        _publishing = false;
        Refresh();
    }

    private void Refresh()
    {
        _bar.Background = GradientToBrush.Make(new Gradient { Stops = _stops });
        _delete.IsEnabled = _stops.Count > 1;
        _stopLabel.Text = _stops.Count == 1 ? "Solid colour" : $"Stop {_selected + 1} of {_stops.Count} · {Math.Round(_stops[_selected].Position * 100)}%";
        _publishing = true;
        var cf = ColorF.Hex(_stops[_selected].Color);
        SetValue(PickerColorProperty, Color.FromRgb((byte)Math.Round(cf.R * 255), (byte)Math.Round(cf.G * 255), (byte)Math.Round(cf.B * 255)));
        _publishing = false;
        LayoutStops();
    }

    private void LayoutStops()
    {
        _stopsCanvas.Children.Clear();
        double w = _bar.ActualWidth;
        for (int i = 0; i < _stops.Count; i++)
        {
            int index = i;
            var cf = ColorF.Hex(_stops[i].Color);
            bool sel = i == _selected;
            var handle = new Border
            {
                Width = 16, Height = 22, CornerRadius = new CornerRadius(5), Cursor = Cursors.SizeWE,
                Background = new SolidColorBrush(Color.FromRgb((byte)(cf.R * 255), (byte)(cf.G * 255), (byte)(cf.B * 255))),
                BorderBrush = sel ? Brushes.White : new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                BorderThickness = new Thickness(sel ? 2 : 1),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.5 },
            };
            Canvas.SetLeft(handle, _stops[i].Position * Math.Max(0, w - 16));
            handle.MouseLeftButtonDown += (s, e) =>
            {
                _selected = index; _dragging = index;
                handle.CaptureMouse(); Focus();
                e.Handled = true;
                Refresh();
            };
            handle.MouseMove += (s, e) =>
            {
                if (_dragging != index || e.LeftButton != MouseButtonState.Pressed) return;
                double x = e.GetPosition(_stopsCanvas).X - 8;
                _stops[index].Position = (float)Math.Clamp(x / Math.Max(1, w - 16), 0, 1);
                Canvas.SetLeft(handle, _stops[index].Position * Math.Max(0, w - 16));
                _publishing = true;
                Gradient = new Gradient { Stops = _stops.Select(st => new GradientStop(st.Position, st.Color)).ToList() };
                _publishing = false;
                _bar.Background = GradientToBrush.Make(new Gradient { Stops = _stops });
                _stopLabel.Text = $"Stop {index + 1} of {_stops.Count} · {Math.Round(_stops[index].Position * 100)}%";
            };
            handle.MouseLeftButtonUp += (s, e) =>
            {
                if (_dragging < 0) return;
                handle.ReleaseMouseCapture();
                _dragging = -1;
                // keep stops ordered after a drag, preserving which one is selected
                var selStop = _stops[index];
                _stops = _stops.OrderBy(st => st.Position).ToList();
                _selected = _stops.IndexOf(selStop);
                Publish();
                EditCommitted?.Invoke();
            };
            _stopsCanvas.Children.Add(handle);
        }
    }

    private void OnBarClick(object sender, MouseButtonEventArgs e)
    {
        double t = Math.Clamp(e.GetPosition(_bar).X / Math.Max(1, _bar.ActualWidth), 0, 1);
        var g = new Gradient { Stops = _stops };
        var c = g.Sample((float)t);
        var stop = new GradientStop((float)t, c.ToHex());
        _stops.Add(stop);
        _stops = _stops.OrderBy(s => s.Position).ToList();
        _selected = _stops.IndexOf(stop);
        Focus();
        Publish();
        EditCommitted?.Invoke();
    }

    private void DeleteSelected()
    {
        if (_stops.Count <= 1) return;
        _stops.RemoveAt(_selected);
        _selected = Math.Clamp(_selected - 1, 0, _stops.Count - 1);
        Publish();
        EditCommitted?.Invoke();
    }

    private void Reverse()
    {
        foreach (var s in _stops) s.Position = 1 - s.Position;
        _stops = _stops.OrderBy(s => s.Position).ToList();
        _selected = _stops.Count - 1 - _selected;
        Publish();
        EditCommitted?.Invoke();
    }

    private void Distribute()
    {
        for (int i = 0; i < _stops.Count; i++) _stops[i].Position = _stops.Count == 1 ? 0 : i / (float)(_stops.Count - 1);
        Publish();
        EditCommitted?.Invoke();
    }
}
