using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ESeriesWiring.Controls;

/// <summary>Prints diagrams and pictures (on one page or enlarged on several) and texts, always black on white.</summary>
static class Printer
{
    public static void Print(ExportContent content, PrintExtent extent)
    {
        content = content.AsDrawing();
        var dialog = new PrintDialog();
        dialog.PrintTicket.PageOrientation = content.IsLandscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (dialog.ShowDialog() == true)
            dialog.PrintDocument(content.Paginate(new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight), Side(extent)), content.Title);
    }

    static int Side(PrintExtent extent) => extent switch
    {
        PrintExtent.Pages4 => 2,
        PrintExtent.Pages9 => 3,
        _ => 1,
    };

    /// <summary>Draws the scans one after the other as the printer asks for them: a chapter can have sixty.</summary>
    internal sealed class SheetPages(ExportContent content, Size paper) : DocumentPaginator
    {
        public override bool IsPageCountValid => true;

        public override int PageCount => content.SheetNumbers.Count;

        public override Size PageSize
        {
            get => paper;
            set { }
        }

        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int number)
        {
            string title = PageCount == 1 ? content.Title : $"{content.Title}, {number + 1} / {PageCount}";
            return ExportContent.OfSheet(content.Sheets!, content.SheetNumbers[number], title).Paginate(paper).GetPage(0);
        }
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
