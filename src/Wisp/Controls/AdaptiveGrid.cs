using System.Windows;
using System.Windows.Controls;

namespace Wisp.Controls;

/// <summary>
/// Lays items out in as many equal columns as fit (each at least <see cref="MinItemWidth"/>),
/// stretching them so every row spans the full width — no ragged right edge at any window size.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(260.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(6, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private int _cols = 1;
    private double _itemWidth;
    private readonly List<double> _rowHeights = new();

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? MinItemWidth * 3 + Gap * 2 : available.Width;
        _cols = Math.Clamp((int)((width + Gap) / (MinItemWidth + Gap)), 1, Math.Max(1, MaxColumns));
        _itemWidth = Math.Max(0, (width - Gap * (_cols - 1)) / _cols);
        _rowHeights.Clear();
        double rowH = 0;
        int i = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(_itemWidth, double.PositiveInfinity));
            rowH = Math.Max(rowH, child.DesiredSize.Height);
            if (++i % _cols == 0) { _rowHeights.Add(rowH); rowH = 0; }
        }
        if (i % _cols != 0) _rowHeights.Add(rowH);
        double total = _rowHeights.Sum() + Gap * Math.Max(0, _rowHeights.Count - 1);
        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        int i = 0;
        foreach (UIElement child in InternalChildren)
        {
            int row = i / _cols, col = i % _cols;
            if (col == 0 && row > 0) y += _rowHeights[row - 1] + Gap;
            child.Arrange(new Rect(col * (_itemWidth + Gap), y, _itemWidth, _rowHeights.Count > row ? _rowHeights[row] : child.DesiredSize.Height));
            i++;
        }
        return final;
    }
}
