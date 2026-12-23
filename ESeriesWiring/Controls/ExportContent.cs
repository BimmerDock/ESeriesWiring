using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring.Controls;

/// <summary>What is printed or saved: a drawing or a part of it, a page of text, or pages of a manual. Always black on white.</summary>
sealed class ExportContent
{
    public required string Title { get; init; }

    /// <summary>The diagram, the picture or the scan.</summary>
    public Drawing? Drawing { get; private init; }

    /// <summary>The part of <see cref="Drawing"/> that is wanted.</summary>
    public Rect Area { get; private init; }

    /// <summary>The wire labels that get their colours.</summary>
    public IReadOnlyList<WireMark> Wires { get; private init; } = [];

    /// <summary>Pixels per unit of the drawing where it is made of pixels itself.</summary>
    public double? Sharpness { get; private init; }

    /// <summary>A text. It is not the one on the screen, so its size can be changed.</summary>
    public FlowDocument? Page { get; private init; }

    /// <summary>The manual whose original pages are wanted.</summary>
    public SheetsViewModel? Sheets { get; private init; }

    /// <summary>Which of its pages.</summary>
    public IReadOnlyList<int> SheetNumbers { get; private init; } = [];

    /// <param name="visible">Only this part of it.</param>
    public static ExportContent Of(Diagram diagram, Rect? visible, string title, bool wireColours, bool paintWires)
    {
        var (drawing, _, wires) = DiagramRenderer.Render(diagram, dark: false, Colors.Black, paintWires);
        return new ExportContent { Title = title, Drawing = drawing, Area = visible ?? DiagramRenderer.AreaOf(diagram), Wires = wireColours ? wires : [] };
    }

    /// <param name="whole">The size of the picture, in the units of <paramref name="visible"/>.</param>
    public static ExportContent Of(ImageSource picture, Rect whole, Rect? visible, string title) => new()
    {
        Title = title,
        Drawing = new ImageDrawing(picture, whole),
        Area = visible ?? whole,
        Sharpness = (picture as BitmapSource)?.PixelWidth / whole.Width,
    };

    /// <param name="all">All pages of the chapter, and not only the one that is open.</param>
    public static ExportContent Of(SheetsViewModel sheets, bool all, string title) => new()
    {
        Title = all || !sheets.HasSeveral ? title : $"{title}, {sheets.PageText}",
        Sheets = sheets,
        SheetNumbers = all ? Enumerable.Range(0, sheets.Count).ToList() : [sheets.Index],
    };

    public static ExportContent Of(FlowDocument page, string title) => new() { Title = title, Page = page };

    /// <summary>A page of the manual as a drawing.</summary>
    /// <exception cref="InvalidDataException"/>
    public static ExportContent OfSheet(SheetsViewModel sheets, int number, string title)
    {
        var picture = Task.Run(() => sheets.RenderAsync(number)).GetAwaiter().GetResult();
        return Of(picture, new Rect(0, 0, ManualPage.Width, sheets.Sheets.Pages[number].Height), null, title);
    }

    /// <summary>A single page of a manual is a drawing too, which can be enlarged on several sheets of paper.</summary>
    public ExportContent AsDrawing() => Sheets != null && SheetNumbers.Count == 1 ? OfSheet(Sheets, SheetNumbers[0], Title) : this;

    public bool IsLandscape => Sheets != null ? ManualPage.Width > Sheets.Sheets.Pages[SheetNumbers[0]].Height : Page == null && Area.Width > Area.Height;

    /// <summary>Divides it among sheets of paper.</summary>
    /// <param name="side">How many sheets wide or high a drawing may at most get.</param>
    public DocumentPaginator Paginate(Size paper, int side = 1)
    {
        if (Sheets != null)
            return new Printer.SheetPages(this, paper);
        if (Page == null)
            return new Printer.Pages(Drawing!, Area, paper, side, Title, Wires);
        Page.PageWidth = paper.Width;
        Page.PageHeight = paper.Height;
        Page.PagePadding = new Thickness(PrintLayout.Margin + 12);
        Page.ColumnWidth = double.PositiveInfinity;
        Page.Foreground = Brushes.Black;
        var pages = ((IDocumentPaginatorSource)Page).DocumentPaginator;
        pages.ComputePageCount();
        return pages;
    }
}
