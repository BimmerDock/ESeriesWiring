using System.Windows;
using System.Windows.Media;

namespace ESeriesWiring.Controls;

/// <summary>What the user wants on paper of a diagram or picture.</summary>
public enum PrintExtent
{
    /// <summary>All of it on one page.</summary>
    Whole,
    /// <summary>The part that can be seen in the window, on one page.</summary>
    Visible,
    /// <summary>All of it, two pages wide and high.</summary>
    Pages4,
    /// <summary>All of it, three pages wide and high.</summary>
    Pages9,
}

/// <summary>A page of a drawing.</summary>
/// <param name="Area">Where the drawing is on the paper; what does not fit into it is on the other pages.</param>
/// <param name="ToPaper">From the units of the drawing to those of the paper.</param>
/// <param name="Column">0 is the left one.</param>
/// <param name="Row">0 is the top one.</param>
public sealed record PrintPage(Rect Area, Matrix ToPaper, int Column, int Row);

/// <summary>Divides a drawing among pages that can be put together to a large one.</summary>
public static class PrintLayout
{
    /// <summary>1 cm on every side: most printers cannot print closer to the edge.</summary>
    public const double Margin = 38;

    public const double TitleHeight = 24;

    /// <summary>This much of a page is on the page before it too, to glue them together.</summary>
    public const double Overlap = 38;

    /// <param name="area">The part of the drawing that is printed.</param>
    /// <param name="side">How many pages wide or high it may at most get.</param>
    public static IReadOnlyList<PrintPage> Divide(Rect area, Size paper, int side)
    {
        double width = paper.Width - 2 * Margin, height = paper.Height - 2 * Margin - TitleHeight;
        double scale = Math.Min(Joined(side, width) / area.Width, Joined(side, height) / area.Height);
        // The other direction can need fewer
        int columns = Needed(area.Width * scale, width), rows = Needed(area.Height * scale, height);
        double left = (Joined(columns, width) - area.Width * scale) / 2;
        // A single page begins right below its title
        double top = rows == 1 ? 0 : (Joined(rows, height) - area.Height * scale) / 2;
        var pages = new List<PrintPage>();
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                double x = Margin + left - column * (width - Overlap), y = Margin + TitleHeight + top - row * (height - Overlap);
                var page = new Rect(Margin, Margin + TitleHeight, width, height);
                page.Intersect(new Rect(x, y, area.Width * scale, area.Height * scale));
                pages.Add(new PrintPage(page, new Matrix(scale, 0, 0, scale, x - area.X * scale, y - area.Y * scale), column, row));
            }
        }
        return pages;
    }

    static double Joined(int pages, double length) => pages * length - (pages - 1) * Overlap;

    static int Needed(double length, double page) => Math.Max(1, (int)Math.Ceiling((length - Overlap) / (page - Overlap) - 1e-6));
}
