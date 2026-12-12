using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wisp.Engine.Model;
using Wisp.Services;

namespace Wisp.Controls;

/// <summary>Shows a rendered still of a composition, fading in once the thumbnail service delivers it.</summary>
public sealed class ThumbnailImage : FrameworkElement
{
    public static readonly DependencyProperty CompositionProperty = DependencyProperty.Register(nameof(Composition), typeof(CompositionConfig), typeof(ThumbnailImage),
        new PropertyMetadata(null, (d, e) => ((ThumbnailImage)d).Load()));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(ThumbnailImage),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public CompositionConfig? Composition { get => (CompositionConfig?)GetValue(CompositionProperty); set => SetValue(CompositionProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }

    private ImageSource? _image;
    private Color _surface = Color.FromRgb(0x10, 0x11, 0x14);
    private int _token;

    public ThumbnailImage() { Loaded += (_, _) => { if (_image == null) Load(); }; }

    private void Load()
    {
        var comp = Composition;
        int token = ++_token;
        if (comp == null || !IsLoaded && !IsInitialized) return;
        _surface = ThumbnailService.SurfaceFor(comp);
        var cached = ThumbnailService.Instance.Get(comp, bmp =>
        {
            if (token != _token) return;
            _image = bmp;
            Opacity = 0;
            InvalidateVisual();
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        });
        _image = cached;
        if (cached != null) { BeginAnimation(OpacityProperty, null); Opacity = 1; }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var rect = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.PushClip(new RectangleGeometry(rect, CornerRadius, CornerRadius));
        dc.DrawRectangle(new SolidColorBrush(_surface), null, rect);
        if (_image != null)
        {
            // cover-fit: crop the still to the element's aspect ratio
            double iw = _image.Width, ih = _image.Height;
            double scale = Math.Max(rect.Width / iw, rect.Height / ih);
            double w = iw * scale, h = ih * scale;
            dc.DrawImage(_image, new Rect((rect.Width - w) / 2, (rect.Height - h) / 2, w, h));
        }
        dc.Pop();
    }
}
