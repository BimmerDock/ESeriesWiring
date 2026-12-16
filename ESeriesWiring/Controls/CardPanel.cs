using System.Windows;
using System.Windows.Controls;

namespace ESeriesWiring.Controls;

/// <summary>
/// Equal cards that fill the whole width: they grow with the window, and the number of columns is chosen so that all of
/// them can be seen at once if possible, with few gaps in the last row.
/// </summary>
public sealed class CardPanel : Panel
{
    public static readonly DependencyProperty LeastWidthProperty = DependencyProperty.Register(nameof(LeastWidth), typeof(double), typeof(CardPanel),
        new FrameworkPropertyMetadata(210.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MostWidthProperty = DependencyProperty.Register(nameof(MostWidth), typeof(double), typeof(CardPanel),
        new FrameworkPropertyMetadata(380.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(CardPanel),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The height in which the cards can be seen without scrolling.</summary>
    public static readonly DependencyProperty VisibleHeightProperty = DependencyProperty.Register(nameof(VisibleHeight), typeof(double), typeof(CardPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    int columns = 1;
    double cardWidth, cardHeight;

    public double LeastWidth
    {
        get => (double)GetValue(LeastWidthProperty);
        set => SetValue(LeastWidthProperty, value);
    }

    public double MostWidth
    {
        get => (double)GetValue(MostWidthProperty);
        set => SetValue(MostWidthProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public double VisibleHeight
    {
        get => (double)GetValue(VisibleHeightProperty);
        set => SetValue(VisibleHeightProperty, value);
    }

    /// <param name="heightOf">The height of a card of a given width.</param>
    internal static int ChooseColumns(int count, double width, double visibleHeight, double least, double most, double gap, Func<double, double> heightOf)
    {
        int many = Math.Max(1, (int)Math.Floor((width + gap) / (least + gap)));
        int few = Math.Clamp((int)Math.Ceiling((width + gap) / (most + gap)), 1, many);
        // The fewer columns, the larger the cards
        int best = 0, bestEmpty = int.MaxValue;
        for (int c = few; c <= many; c++)
        {
            int rows = (count + c - 1) / c, empty = rows * c - count;
            if (rows * (heightOf(WidthOf(c, width, gap)) + gap) - gap <= visibleHeight && empty < bestEmpty)
                (best, bestEmpty) = (c, empty);
        }
        return best > 0 ? best : many;
    }

    static double WidthOf(int columns, double width, double gap) => Math.Floor((width - gap * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size available)
    {
        if (InternalChildren.Count == 0 || double.IsInfinity(available.Width))
            return new Size();
        columns = ChooseColumns(InternalChildren.Count, available.Width, VisibleHeight, LeastWidth, MostWidth, Gap, HeightOf);
        cardWidth = Math.Max(0, WidthOf(columns, available.Width, Gap));
        cardHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(cardWidth, double.PositiveInfinity));
            cardHeight = Math.Max(cardHeight, child.DesiredSize.Height);
        }
        int rows = (InternalChildren.Count + columns - 1) / columns;
        return new Size(available.Width, rows * (cardHeight + Gap) - Gap);

        double HeightOf(double width)
        {
            InternalChildren[0].Measure(new Size(width, double.PositiveInfinity));
            return InternalChildren[0].DesiredSize.Height;
        }
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % columns * (cardWidth + Gap), i / columns * (cardHeight + Gap), cardWidth, cardHeight));
        return final;
    }
}

/// <summary>As wide as it may be, and as high as the proportions of the picture in it ask for.</summary>
public sealed class ProportionalBox : Decorator
{
    /// <summary>Height for a width of 1.</summary>
    public double Ratio { get; set; } = 0.75;

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 0 : available.Width;
        var size = new Size(width, Math.Round(width * Ratio));
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(final));
        return final;
    }
}
