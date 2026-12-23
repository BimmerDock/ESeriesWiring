using System.Windows;
using System.Windows.Media;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring.Controls;

/// <summary>A scanned page of a manual, with the places marked where a text was found.</summary>
public sealed class SheetView : ZoomView
{
    public static readonly DependencyProperty SheetsProperty = DependencyProperty.Register(nameof(Sheets), typeof(SheetsViewModel), typeof(SheetView),
        new FrameworkPropertyMetadata(null, (d, e) => ((SheetView)d).OnSheetsChanged(e.OldValue as SheetsViewModel)));

    public static readonly DependencyProperty FindTextProperty = DependencyProperty.Register(nameof(FindText), typeof(string), typeof(SheetView),
        new FrameworkPropertyMetadata("", (d, _) => ((SheetView)d).Sheets?.Find(((SheetView)d).FindText ?? "")));

    static readonly Brush MatchBrush = Frozen(Color.FromArgb(0x70, 0xFF, 0xD0, 0x00));
    static readonly Brush CurrentMatchBrush = Frozen(Color.FromArgb(0xB0, 0xFF, 0x98, 0x00));

    ManualSheet? shown;
    IReadOnlyList<ManualLine>? shownMark;

    public SheetView() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    public SheetsViewModel? Sheets
    {
        get => (SheetsViewModel?)GetValue(SheetsProperty);
        set => SetValue(SheetsProperty, value);
    }

    public string FindText
    {
        get => (string)GetValue(FindTextProperty);
        set => SetValue(FindTextProperty, value);
    }

    protected override object? Source => Sheets?.Picture;

    /// <summary>In the units of the recognised lines.</summary>
    protected override Rect Extent => Sheets?.PicturePage is { } page ? new Rect(0, 0, ManualPage.Width, page.Height) : Rect.Empty;

    static Brush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    void OnSheetsChanged(SheetsViewModel? old)
    {
        if (old != null)
            old.MarksChanged -= Update;
        shown = null;
        shownMark = null;
        if (Sheets != null)
        {
            Sheets.MarksChanged += Update;
            Sheets.Find(FindText ?? "");
        }
        Update();
    }

    void Update()
    {
        if (shown != Sheets?.PicturePage || shown == null)
        {
            shown = Sheets?.PicturePage;
            shownMark = null;
            Reload();
        }
        else
            RedrawOverlay();
        // The mark belongs to the page that is still being drawn otherwise
        if (Sheets is { CurrentMark: { } mark } && shown == Sheets.Page && mark != shownMark)
        {
            shownMark = mark;
            var area = mark.Select(AreaOf).Aggregate(Rect.Union);
            BringIntoView(area, 14.0 / Math.Max(mark[0].Height, 1));
        }
    }

    protected override void Draw(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.White, null, Extent);
        dc.DrawImage(Sheets!.Picture, Extent);
    }

    protected override void DrawOverlay(DrawingContext dc)
    {
        if (Sheets == null || Sheets.PicturePage != Sheets.Page)
            return;
        foreach (var line in Sheets.Marks)
        {
            const int around = 4;
            dc.DrawRoundedRectangle(Sheets.CurrentMark?.Contains(line) == true ? CurrentMatchBrush : MatchBrush, null,
                Rect.Inflate(AreaOf(line), around, around), 4, 4);
        }
    }

    static Rect AreaOf(ManualLine line) => new(line.X, line.Y, line.Width, line.Height);
}
