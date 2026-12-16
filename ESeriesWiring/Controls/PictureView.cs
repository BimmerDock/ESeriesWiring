using System.Windows;
using System.Windows.Media;

namespace ESeriesWiring.Controls;

/// <summary>A single picture (component location, connector view) that can be zoomed like a diagram.</summary>
public sealed class PictureView : ZoomView
{
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(nameof(Picture), typeof(ImageSource), typeof(PictureView),
        new FrameworkPropertyMetadata(null, (d, _) => ((PictureView)d).Reload()));

    public PictureView() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    public ImageSource? Picture
    {
        get => (ImageSource?)GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    protected override object? Source => Picture;

    protected override Rect Extent => Picture is { } p ? new Rect(0, 0, p.Width, p.Height) : Rect.Empty;

    protected override void Draw(DrawingContext dc)
    {
        // The pictures are partly transparent line drawings made for white paper
        dc.DrawRectangle(Brushes.White, null, Extent);
        dc.DrawImage(Picture, Extent);
    }
}
