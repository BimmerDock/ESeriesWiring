using System.Text;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Tests;

public class ReaderTests
{
    [Fact]
    public void Diagram_texts_have_the_sizes_of_the_shared_style_sheet()
    {
        // t2 is not declared in the file: every fifth diagram leaves that to styles/svg.css
        var diagram = SvgDiagramReader.Read(MadeUpWds.Svg("A1", "BR/SW"));
        Assert.Equal((10, 20, 400, 300), (diagram.X, diagram.Y, diagram.Width, diagram.Height));
        Assert.Equal([("A1", 42.0), ("BR/SW", 31.0)], diagram.Texts.Select(t => (t.Text, t.Size)));
        Assert.Equal(["A1"], diagram.Codes);
        Assert.Equal(["A1"], SvgDiagramReader.FindCodes(MadeUpWds.Svg("A1", "BR/SW")));
        Assert.Equal((null, "#000000", 8.0), (diagram.Shapes[1].Fill, diagram.Shapes[1].Stroke, diagram.Shapes[1].StrokeWidth));
    }

    [Fact]
    public void A_size_in_the_file_wins_over_the_shared_one()
    {
        var diagram = SvgDiagramReader.Read("""<svg viewBox="0 0 10 10"><style>text.t2 {font-size:12}</style><text class="t2"><tspan x="1" y="2">abc</tspan></text></svg>""");
        Assert.Equal(12, diagram.Texts.Single().Size);
    }

    [Fact]
    public void A_symbol_is_fitted_into_its_place()
    {
        var diagram = SvgDiagramReader.Read("""
            <svg viewBox="0 0 100 100" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><symbol id="s" viewBox="0 0 10 10"><line x1="0" y1="0" x2="10" y2="10" stroke="black"/></symbol></defs>
            <use xlink:href="#s" x="20" y="30" width="20" height="20"/></svg>
            """);
        Assert.Equal([2, 0, 0, 2, 20, 30], diagram.Shapes.Single().Matrix!);
    }

    [Theory]
    [InlineData("../svg/sp/SP0000014320.htm", "SP0000014320")]
    [InlineData("../svg/sp/wrapper.htm?file=SP0000050074.htm", "SP0000050074")]
    [InlineData("../zinfo/E99_PA1.htm", "E99_PA1")]
    [InlineData("", null)]
    public void The_document_of_a_link(string link, string? key) => Assert.Equal(key, WdsTreeReader.DocKeyOf(link));

    [Theory]
    [InlineData("A51*1B Adapter", "A51", "A51*1B")]
    [InlineData("A51 Module", "A51", "A51")]
    [InlineData("Drive", null, null)]
    public void The_code_of_a_folder(string name, string? id, string? code) => Assert.Equal(code, WdsTreeReader.CodeOf(name, id));

    [Fact]
    public void Reads_a_tree()
    {
        var root = WdsTreeReader.Read(new MemoryStream(Encoding.UTF8.GetBytes("""
            <root name="E99"><folder name="Empty"/><folder name="A1  Unit" id="A1"><leaf name="A1" link="../zinfo/X.htm" image="13"/></folder></root>
            """)));
        Assert.Equal(["Empty", "A1 Unit"], root.Children.Select(c => c.Name));
        Assert.Equal(("X", DocKind.Location), (root.Children[1].Children[0].DocKey, root.Children[1].Children[0].Kind));
    }

    [Fact]
    public void Reads_a_page_with_a_table()
    {
        var page = HtmlDocumentReader.Read("""
            <html><body><h1>A1 Unit</h1><p>Text &amp; more<br>second line</p>
            <table><tr><th>Pin</th><th>Signal</th></tr><tr><td>1</td><td>Ground</td></tr></table></body></html>
            """);
        Assert.Equal("A1 Unit", page.Title);
        Assert.False(page.IsTruncated);
        Assert.Equal(2, page.Blocks.OfType<DocTable>().Single().Rows.Count);
        string text = HtmlDocumentReader.PlainText(page);
        Assert.Contains("Text & more", text);
        Assert.Contains("Ground", text);
    }

    [Fact]
    public void A_damaged_page_is_shown_as_far_as_it_goes()
    {
        var page = HtmlDocumentReader.Read("<html><body><h1>A1 Unit</h1><table><tr><td>Grou");
        Assert.True(page.IsTruncated);
        Assert.Equal("A1 Unit", page.Title);
        // Nothing is lost when only the last tag is missing
        Assert.False(HtmlDocumentReader.Read("<html><body><h1>A1 Unit</h1></body>  ").IsTruncated);
    }

    [Fact]
    public void A_title_and_one_picture_is_a_picture()
    {
        var page = HtmlDocumentReader.Read("""<html><body><h1>X1</h1><img src="../../zi_images/pic1.png"></body></html>""");
        Assert.True(page.IsPicture);
        Assert.Equal("pic1", Path.GetFileNameWithoutExtension(page.Images.Single()));
    }

    [Theory]
    [InlineData("BR", "BR")]
    [InlineData("WS/RT/GE", "WS,RT,GE")]
    [InlineData("XX/RT", null)]
    [InlineData("A65", null)]
    [InlineData("BRSWX", null)]
    public void Wire_labels(string text, string? colours) =>
        Assert.Equal(colours, WireColours.Parse(text) is { } found ? string.Join(',', found.Select(c => c.Code)) : null);
}
