using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Wisp.Engine.Core;
using Wisp.Engine.Model;

namespace Wisp.Controls;

public sealed class BoolToVisibility : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type t, object p, CultureInfo c) => (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => (value is Visibility.Visible) ^ Invert;
}

public sealed class NullToVisibility : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        bool has = value != null && !(value is string s && s.Length == 0) && !(value is int i && i == 0);
        return has ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>True when the bound value equals the parameter (for RadioButton groups bound to enums/ints).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type t, object? p, CultureInfo c) => Equals(value?.ToString(), p?.ToString());
    public object? ConvertBack(object value, Type t, object? p, CultureInfo c)
    {
        if (value is not true) return Binding.DoNothing;
        if (t.IsEnum && p != null) return Enum.Parse(t, p.ToString()!);
        if (t == typeof(int) && int.TryParse(p?.ToString(), out var i)) return i;
        return p;
    }
}

public sealed class InvertBool : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

public sealed class HexToBrush : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        var cf = ColorF.Hex(value?.ToString() ?? "#FFFFFF");
        var b = new SolidColorBrush(Color.FromRgb((byte)(cf.R * 255), (byte)(cf.G * 255), (byte)(cf.B * 255)));
        b.Freeze();
        return b;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Turns an engine gradient into a horizontal WPF brush.</summary>
public sealed class GradientToBrush : IValueConverter
{
    public static Brush Make(Gradient? g)
    {
        var stops = new GradientStopCollection();
        if (g != null)
            foreach (var s in g.Stops.OrderBy(s => s.Position))
            {
                var cf = ColorF.Hex(s.Color);
                stops.Add(new System.Windows.Media.GradientStop(Color.FromRgb((byte)(cf.R * 255), (byte)(cf.G * 255), (byte)(cf.B * 255)), s.Position));
            }
        if (stops.Count == 0) stops.Add(new System.Windows.Media.GradientStop(Colors.White, 0));
        var b = new LinearGradientBrush(stops, new Point(0, 0.5), new Point(1, 0.5));
        b.Freeze();
        return b;
    }
    public object Convert(object? value, Type t, object p, CultureInfo c) => Make(value as Gradient);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class UpperConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => value?.ToString()?.ToUpperInvariant() ?? "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Preview background for a composition (paper for ink, dark otherwise).</summary>
public sealed class SurfaceConverter : IValueConverter
{
    public static SurfaceConverter Instance { get; } = new();
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is CompositionConfig comp ? Wisp.Services.ThumbnailService.SurfaceFor(comp) : Color.FromRgb(0x10, 0x11, 0x14);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
