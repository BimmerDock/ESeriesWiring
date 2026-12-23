using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring.Controls;

/// <summary>Prints diagrams and pictures (on one page or enlarged on several) and texts, always black on white.</summary>
static class Printer
{
    /// <param name="visible">The part that is seen in the window, for <see cref="PrintExtent.Visible"/>.</param>
    public static void Print(Diagram diagram, PrintExtent extent, Rect visible, string title, bool wireColours, bool paintWires)
    {
        var (drawing, _, wires) = DiagramRenderer.Render(diagram, dark: false, Colors.Black, paintWires);
        var whole = DiagramRenderer.AreaOf(diagram);
        PrintDrawing(drawing, extent == PrintExtent.Visible ? visible : whole, Side(extent), title, wireColours ? wires : []);
    }

    public static void Print(ImageSource picture, PrintExtent extent, Rect visible, string title)
    {
        Print(picture, new Rect(0, 0, picture.Width, picture.Height), extent, visible, title);
    }

    /// <param name="whole">The size of the picture, in the units of <paramref name="visible"/>.</param>
    public static void Print(ImageSource picture, Rect whole, PrintExtent extent, Rect visible, string title)
    {
        PrintDrawing(new ImageDrawing(picture, whole), extent == PrintExtent.Visible ? visible : whole, Side(extent), title, []);
    }

    /// <summary>All pages of a manual's chapter, each on a sheet of its own.</summary>
    public static void Print(SheetsViewModel sheets, string title)
    {
        var dialog = new PrintDialog();
        var first = sheets.Sheets.Pages[0];
        dialog.PrintTicket.PageOrientation = ManualPage.Width > first.Height ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (dialog.ShowDialog() == true)
            dialog.PrintDocument(new SheetPages(sheets, new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight), title), title);
    }

    /// <summary>Draws the scans one after the other as the printer asks for them: a chapter can have sixty.</summary>
    internal sealed class SheetPages(SheetsViewModel sheets, Size paper, string title) : DocumentPaginator
    {
        public override bool IsPageCountValid => true;

        public override int PageCount => sheets.Count;

        public override Size PageSize
        {
            get => paper;
            set { }
        }

        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int number)
        {
            var area = new Rect(0, 0, ManualPage.Width, sheets.Sheets.Pages[number].Height);
            var picture = Task.Run(() => sheets.RenderAsync(number)).GetAwaiter().GetResult();
            return new Pages(new ImageDrawing(picture, area), area, paper, 1, $"{title}, {number + 1} / {PageCount}", []).GetPage(0);
        }
    }

    static int Side(PrintExtent extent) => extent switch
    {
        PrintExtent.Pages4 => 2,
        PrintExtent.Pages9 => 3,
        _ => 1,
    };

    public static void Print(FlowDocument page, string title)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
            return;
        // The page on the screen gets its old layout back afterwards
        var (width, height, padding, column, ink) = (page.PageWidth, page.PageHeight, page.PagePadding, page.ColumnWidth, page.ReadLocalValue(TextElement.ForegroundProperty));
        try
        {
            page.PageWidth = dialog.PrintableAreaWidth;
            page.PageHeight = dialog.PrintableAreaHeight;
            page.PagePadding = new Thickness(PrintLayout.Margin + 12);
            page.ColumnWidth = double.PositiveInfinity;
            page.Foreground = Brushes.Black;
            dialog.PrintDocument(((IDocumentPaginatorSource)page).DocumentPaginator, title);
        }
        finally
        {
            (page.PageWidth, page.PageHeight, page.PagePadding, page.ColumnWidth) = (width, height, padding, column);
            if (ink != DependencyProperty.UnsetValue)
                page.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        }
    }

    static void PrintDrawing(Drawing drawing, Rect area, int side, string title, IReadOnlyList<WireMark> wires)
    {
        var dialog = new PrintDialog();
        dialog.PrintTicket.PageOrientation = area.Width > area.Height ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (dialog.ShowDialog() == true)
            dialog.PrintDocument(new Pages(drawing, area, new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight), side, title, wires), title);
    }

    /// <summary>The pages of a drawing, as the printer gets them.</summary>
    internal sealed class Pages(Drawing drawing, Rect area, Size paper, int side, string title, IReadOnlyList<WireMark> wires) : DocumentPaginator
    {
        static readonly Pen CutLine = MakeCutLine();

        readonly IReadOnlyList<PrintPage> pages = PrintLayout.Divide(area, paper, side);

        public override bool IsPageCountValid => true;

        public override int PageCount => pages.Count;

        public override Size PageSize
        {
            get => paper;
            // The paper is chosen before the drawing is divided
            set { }
        }

        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int number)
        {
            var page = pages[number];
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                string text = pages.Count == 1 ? title : $"{number + 1}/{pages.Count}  {title}";
                var heading = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.Black, 1)
                {
                    MaxTextWidth = paper.Width - 2 * PrintLayout.Margin,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                dc.DrawText(heading, new Point(PrintLayout.Margin, PrintLayout.Margin));
                dc.PushClip(new RectangleGeometry(page.Area));
                dc.PushTransform(new MatrixTransform(page.ToPaper));
                dc.DrawDrawing(drawing);
                // Paper shows finer lines than the screen
                DiagramRenderer.DrawWires(dc, wires, page.ToPaper.M11 * 2);
                dc.Pop();
                dc.Pop();
                // Cut along the line and put over the page before it
                if (page.Column > 0)
                    dc.DrawLine(CutLine, new Point(PrintLayout.Margin + PrintLayout.Overlap, page.Area.Top), new Point(PrintLayout.Margin + PrintLayout.Overlap, page.Area.Bottom));
                double top = PrintLayout.Margin + PrintLayout.TitleHeight + PrintLayout.Overlap;
                if (page.Row > 0)
                    dc.DrawLine(CutLine, new Point(page.Area.Left, top), new Point(page.Area.Right, top));
            }
            return new DocumentPage(visual, paper, new Rect(paper), page.Area);
        }

        static Pen MakeCutLine()
        {
            var pen = new Pen(Brushes.Gray, 0.6) { DashStyle = new DashStyle([8, 6], 0) };
            pen.Freeze();
            return pen;
        }
    }
}
