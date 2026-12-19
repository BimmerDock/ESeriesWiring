using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Documents;

/// <summary>Reads a page of "zinfo" into headings, paragraphs, lists, tables and pictures.</summary>
public static partial class HtmlDocumentReader
{
    public static WdsDocument Read(string html)
    {
        var root = HtmlNode.Parse(html, out bool truncated);
        return Read(root.Find("body") ?? root, truncated);
    }

    internal static WdsDocument Read(HtmlNode body, bool truncated)
    {
        var blocks = new BlockReader(false).Read(body);
        // Filler paragraphs (a lone dot, used to make room below pictures) and empty headings say nothing
        blocks.RemoveAll(b => b is DocHeading { Text: "" } || b is DocParagraph p && p.Inlines.All(i => i.Text.Trim() is "" or "."));
        return new WdsDocument
        {
            Title = blocks.OfType<DocHeading>().FirstOrDefault()?.Text ?? "",
            Blocks = blocks,
            IsTruncated = truncated,
        };
    }

    /// <summary>The type of the page, from its "DiagnosisDocument" meta.</summary>
    public static string? ReadMeta(string html) => MetaType().Match(html) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>All the text of the page, for the full text search.</summary>
    public static string PlainText(WdsDocument document)
    {
        var text = new StringBuilder();
        Append(document.Blocks);
        return text.ToString();

        void Append(IEnumerable<DocBlock> blocks)
        {
            foreach (var block in blocks)
            {
                switch (block)
                {
                    case DocHeading h:
                        text.Append(h.Text).Append('\n');
                        break;
                    case DocParagraph p:
                        text.AppendJoin("", p.Inlines.Select(i => i.Text)).Append('\n');
                        break;
                    case DocList list:
                        foreach (var item in list.Items)
                            Append(item);
                        break;
                    case DocTable table:
                        foreach (var cell in table.Rows.SelectMany(r => r.Cells))
                            Append(cell.Blocks);
                        break;
                }
            }
        }
    }

    /// <summary>Collects the blocks below one node; loose text between them becomes paragraphs.</summary>
    sealed class BlockReader(bool hint)
    {
        readonly List<DocBlock> blocks = [];
        readonly List<DocInline> line = [];
        bool hint = hint;

        public List<DocBlock> Read(HtmlNode parent)
        {
            Walk(parent, DocStyle.Normal);
            Flush();
            return blocks;
        }

        void Flush()
        {
            var inlines = Tidy(line);
            if (inlines.Count > 0)
                blocks.Add(new DocParagraph(inlines, hint));
            line.Clear();
        }

        void Walk(HtmlNode node, DocStyle style)
        {
            foreach (var child in node.Children)
                Visit(child, style);
        }

        void Visit(HtmlNode node, DocStyle style)
        {
            switch (node.Tag)
            {
                case null:
                    line.Add(new DocInline(Spaces().Replace(node.Text, " "), style));
                    break;
                case "br":
                    line.Add(new DocInline("\n", style));
                    break;
                case "em" or "b" or "strong" or "i":
                    Walk(node, DocStyle.Emphasis);
                    break;
                case "sup":
                    Walk(node, DocStyle.Superscript);
                    break;
                case "sub":
                    Walk(node, DocStyle.Subscript);
                    break;
                case "h1" or "h2" or "h3" or "h4":
                    Flush();
                    blocks.Add(new DocHeading(node.Tag[1] - '0', InnerText(node)));
                    break;
                case "p" or "div" or "body" or "html":
                {
                    Flush();
                    bool outer = hint;
                    hint |= node.Attribute("class") == "hint";
                    Walk(node, style);
                    Flush();
                    hint = outer;
                    break;
                }
                case "img":
                    Flush();
                    if (node.Attribute("src") is { Length: > 0 } source)
                    {
                        string name = source[(source.LastIndexOf('/') + 1)..];
                        blocks.Add(DocVideo.IsVideo(name) ? new DocVideo(name) : new DocImage(name));
                    }
                    break;
                case "ul" or "ol":
                    Flush();
                    blocks.Add(new DocList(node.Tag == "ol", node.Children.Where(c => c.Tag == "li")
                        .Select(c => (IReadOnlyList<DocBlock>)new BlockReader(hint).Read(c)).ToList()));
                    break;
                case "table":
                    Flush();
                    blocks.Add(ReadTable(node));
                    break;
                case "head" or "script" or "style" or "title":
                    break;
                default:
                    Walk(node, style);
                    break;
            }
        }

        DocTable ReadTable(HtmlNode table)
        {
            var widths = new List<double>();
            var rows = new List<DocRow>();
            Collect(table);
            return new DocTable(widths, rows);

            void Collect(HtmlNode node)
            {
                foreach (var child in node.Children)
                {
                    switch (child.Tag)
                    {
                        case "col":
                            widths.Add(double.TryParse(child.Attribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) ? w : 0);
                            break;
                        case "tr":
                            var cells = child.Children.Where(c => c.Tag is "td" or "th")
                                .Select(c => new DocCell(new BlockReader(hint).Read(c), c.Tag == "th", Span(c, "colspan"), Span(c, "rowspan"))).ToList();
                            // The pin tables have an empty row below each pin, for notes on the printout
                            if (cells.Any(c => c.Blocks.Count > 0))
                                rows.Add(new DocRow(cells));
                            break;
                        case "thead" or "tbody" or "tfoot" or "colgroup":
                            Collect(child);
                            break;
                    }
                }
            }
        }

        static int Span(HtmlNode cell, string name) => int.TryParse(cell.Attribute(name), out int n) && n > 1 ? n : 1;
    }

    /// <summary>Joins neighbours of the same style and removes the spaces around line breaks and at both ends.</summary>
    static List<DocInline> Tidy(List<DocInline> line)
    {
        var result = new List<DocInline>();
        foreach (var inline in line)
        {
            if (result.Count > 0 && result[^1].Style == inline.Style)
                result[^1] = result[^1] with { Text = result[^1].Text + inline.Text };
            else
                result.Add(inline);
        }
        for (int i = 0; i < result.Count; i++)
            result[i] = result[i] with { Text = AroundBreak().Replace(Blanks().Replace(result[i].Text, " "), "\n") };
        while (result.Count > 0)
        {
            result[0] = result[0] with { Text = result[0].Text.TrimStart() };
            if (result[0].Text.Length > 0)
                break;
            result.RemoveAt(0);
        }
        while (result.Count > 0)
        {
            result[^1] = result[^1] with { Text = result[^1].Text.TrimEnd() };
            if (result[^1].Text.Length > 0)
                break;
            result.RemoveAt(result.Count - 1);
        }
        return result;
    }

    static string InnerText(HtmlNode node) => string.Join(' ', Collect(node).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static string Collect(HtmlNode node) => node.Tag == null ? node.Text : node.Tag == "br" ? " " : string.Concat(node.Children.Select(Collect));

    [GeneratedRegex(@"DiagnosisDocument""\s+content=""([^""]*)""")]
    private static partial Regex MetaType();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[  ]{2,}")]
    private static partial Regex Blanks();

    [GeneratedRegex(@" *\n *")]
    private static partial Regex AroundBreak();
}
