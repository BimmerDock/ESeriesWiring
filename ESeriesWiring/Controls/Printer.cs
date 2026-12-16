using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ESeriesWiring.Core.Diagrams;

namespace ESeriesWiring.Controls;

/// <summary>Prints a document on one page (diagrams, pictures) or as many as it needs (texts), always black on white.</summary>
static class Printer
{
    const double Margin = 38; // 1 cm

    public static void Print(Diagram diagram, string title, bool wireColours)
    {
        var (drawing, _, wires) = DiagramRenderer.Render(diagram, dark: false, Colors.Black);
        PrintDrawing(drawing, new Rect(diagram.X, diagram.Y, diagram.Width, diagram.Height), title, wireColours ? wires : []);
    }

    public static void Print(ImageSource picture, string title)
    {
        var area = new Rect(0, 0, picture.Width, picture.Height);
        PrintDrawing(new ImageDrawing(picture, area), area, title, []);
    }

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
            page.PagePadding = new Thickness(Margin + 12);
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

    static void PrintDrawing(Drawing drawing, Rect area, string title, IReadOnlyList<WireMark> wires)
    {
        var dialog = new PrintDialog();
        dialog.PrintTicket.PageOrientation = area.Width > area.Height ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (dialog.ShowDialog() != true)
            return;
        const double titleHeight = 24;
        double width = dialog.PrintableAreaWidth - 2 * Margin, height = dialog.PrintableAreaHeight - 2 * Margin - titleHeight;
        double scale = Math.Min(width / area.Width, height / area.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var heading = new FormattedText(title, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.Black, 1)
            {
                MaxTextWidth = width,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(heading, new Point(Margin, Margin));
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, Margin + (width - area.Width * scale) / 2 - area.X * scale, Margin + titleHeight - area.Y * scale));
            dc.DrawDrawing(drawing);
            // Paper shows finer lines than the screen
            DiagramRenderer.DrawWires(dc, wires, scale * 2);
            dc.Pop();
        }
        dialog.PrintVisual(visual, title);
    }
}
