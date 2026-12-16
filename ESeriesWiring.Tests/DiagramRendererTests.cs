using System.Windows;
using ESeriesWiring.Controls;
using ESeriesWiring.Core.Diagrams;

namespace ESeriesWiring.Tests;

public sealed class DiagramRendererTests
{
    static Rect AreaWith(double x, double y, string text)
    {
        var diagram = new Diagram { X = 10, Y = 20, Width = 400, Height = 300 };
        diagram.Texts.Add(new DiagramText(x, y, 31, [new DiagramRun(text, null)]));
        return DiagramRenderer.AreaOf(diagram);
    }

    [Fact]
    public void A_name_at_the_edge_is_not_cut_off()
    {
        var area = AreaWith(350, 100, "Fuel pump control");
        Assert.Equal(10, area.X);
        Assert.Equal(20, area.Y);
        Assert.InRange(area.Right, 550, 700);
        Assert.Equal(320, area.Bottom);
    }

    [Theory]
    [InlineData(60, 100)]
    // Outside from the beginning: the diagram does not want it to be seen
    [InlineData(900, 100)]
    public void Otherwise_the_size_stays(double x, double y) => Assert.Equal(new Rect(10, 20, 400, 300), AreaWith(x, y, "Fuel pump"));
}
