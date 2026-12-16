using System.Windows;
using ESeriesWiring.Controls;

namespace ESeriesWiring.Tests;

public sealed class PrintLayoutTests
{
    /// <summary>A4, lying.</summary>
    static readonly Size Paper = new(1122, 794);

    static readonly Rect Printable = new(PrintLayout.Margin, PrintLayout.Margin + PrintLayout.TitleHeight,
        Paper.Width - 2 * PrintLayout.Margin, Paper.Height - 2 * PrintLayout.Margin - PrintLayout.TitleHeight);

    [Theory]
    [InlineData(5000, 3000)]
    [InlineData(800, 3000)]
    [InlineData(60, 40)]
    public void One_page_has_all_of_it(double width, double height)
    {
        var area = new Rect(100, -50, width, height);
        var page = Assert.Single(PrintLayout.Divide(area, Paper, 1));
        var onPaper = Rect.Transform(area, page.ToPaper);
        Assert.Equal(onPaper.X, page.Area.X, 6);
        Assert.Equal(onPaper.Bottom, page.Area.Bottom, 6);
        Assert.True(Rect.Inflate(Printable, 0.01, 0.01).Contains(onPaper));
        // As large as it can be
        Assert.True(Math.Abs(onPaper.Width - Printable.Width) < 0.01 || Math.Abs(onPaper.Height - Printable.Height) < 0.01);
    }

    [Theory]
    [InlineData(5000, 3400, 2, 4)]
    [InlineData(5000, 3400, 3, 9)]
    // Long and low: no empty pages above and below it
    [InlineData(5000, 900, 2, 2)]
    [InlineData(700, 5000, 3, 3)]
    public void Several_pages_have_all_of_it_and_overlap(double width, double height, int side, int count)
    {
        var area = new Rect(10, 20, width, height);
        var pages = PrintLayout.Divide(area, Paper, side);
        Assert.Equal(count, pages.Count);
        // What each page has, in the units of the drawing
        var parts = pages.Select(p =>
        {
            var back = p.ToPaper;
            back.Invert();
            return Rect.Transform(p.Area, back);
        }).ToList();
        Assert.All(pages, p => Assert.True(Rect.Inflate(Printable, 0.01, 0.01).Contains(p.Area)));
        for (double x = 0.5; x < 50; x++)
        {
            for (double y = 0.5; y < 50; y++)
                Assert.Contains(parts, p => p.Contains(new Point(area.X + x / 50 * width, area.Y + y / 50 * height)));
        }
        double overlap = PrintLayout.Overlap / pages[0].ToPaper.M11;
        foreach (var (page, part) in pages.Zip(parts).Where(p => p.First.Column > 0))
        {
            int before = pages.ToList().FindIndex(p => p.Column == page.Column - 1 && p.Row == page.Row);
            Assert.Equal(overlap, parts[before].Right - part.Left, 3);
        }
    }
}
