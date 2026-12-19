using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ESeriesWiring.Core.Documents;

/// <summary>
/// Reads the text pages of ISTA. They have the content of the WDS pages, but as XML that says what a part is instead of
/// how it looks; here they are given the elements of the WDS pages, so that both look the same.
/// </summary>
public static partial class IstaPageReader
{
    /// <summary>Stands before the page in the library and says which picture a link in it ("G1") means.</summary>
    const string PicturesMark = "pictures";

    /// <summary>The page as it is kept in the library: as ISTA has it, with the names of its pictures.</summary>
    /// <param name="pictures">The link in the page and the name of the picture in the library.</param>
    public static string Prepare(string xml, IEnumerable<(string Link, string Name)> pictures)
    {
        int start = xml.IndexOf("?>", StringComparison.Ordinal) is var end && xml.TrimStart().StartsWith("<?xml") && end > 0 ? end + 2 : 0;
        return $"<?{PicturesMark} {string.Join(' ', pictures.Select(p => $"{p.Link}={p.Name}"))}?>\n{xml[start..].TrimStart()}";
    }

    public static bool IsIstaPage(string text) => text.StartsWith($"<?{PicturesMark} ", StringComparison.Ordinal);

    /// <exception cref="XmlException"/>
    public static WdsDocument Read(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var page = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        var pictures = page.Nodes().OfType<XProcessingInstruction>().Where(i => i.Target == PicturesMark)
            .SelectMany(i => i.Data.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .DistinctBy(p => p[0]).ToDictionary(p => p[0], p => p[1]);
        var body = new HtmlNode { Tag = "body" };
        // <DIAGNOSISDOCUMENT> only wraps the page
        var content = page.Root is { Name.LocalName: "DIAGNOSISDOCUMENT" } root ? root.Elements().FirstOrDefault() ?? root : page.Root!;
        new Converter(pictures).Page(content, body);
        return HtmlDocumentReader.Read(body, truncated: false);
    }

    sealed class Converter(Dictionary<string, string> pictures)
    {
        public void Page(XElement page, HtmlNode body)
        {
            foreach (var child in page.Elements())
            {
                switch (child.Name.LocalName)
                {
                    case "HEADING":
                        // The type of the page ("Functional description"): the app says that itself
                        break;
                    case "DOCUMENTTITLE" or "TITLE":
                        Wrap(body, "h1", child);
                        break;
                    default:
                        Convert(child, body);
                        break;
                }
            }
        }

        void Children(XElement from, HtmlNode to)
        {
            foreach (var node in from.Nodes())
            {
                switch (node)
                {
                    case XText text:
                        to.Children.Add(new HtmlNode { Text = text.Value });
                        break;
                    case XProcessingInstruction { Target: "linebreak" }:
                        to.Children.Add(new HtmlNode { Tag = "br" });
                        break;
                    case XElement element:
                        Convert(element, to);
                        break;
                }
            }
        }

        HtmlNode Wrap(HtmlNode to, string tag, XElement from, params (string Name, string Value)[] attributes)
        {
            var node = Add(to, tag, attributes);
            Children(from, node);
            return node;
        }

        static HtmlNode Add(HtmlNode to, string tag, params (string Name, string Value)[] attributes)
        {
            var node = new HtmlNode { Tag = tag, Attributes = attributes.ToDictionary(a => a.Name, a => a.Value) };
            to.Children.Add(node);
            return node;
        }

        void Convert(XElement e, HtmlNode to)
        {
            switch (e.Name.LocalName)
            {
                case "PARAGRAPH" or "GRAPHICSUBHEADING" or "TITLE-ADDITION":
                    Wrap(to, "p", e);
                    break;
                case "EMPHASIZE":
                    Wrap(to, "em", e);
                    break;
                case "SUPERSCRIPT":
                    Wrap(to, "sup", e);
                    break;
                case "SUBSCRIPT":
                    Wrap(to, "sub", e);
                    break;
                case "HEADING" or "LEAD-TITLE":
                    string above = e.Parent?.Name.LocalName ?? "";
                    if (above is "CHAPTER" or "PLUG" or "PINS" or "LEAD")
                        Wrap(to, "h2", e);
                    else if (above.StartsWith("SUBSECTION"))
                        Wrap(to, "h3", e);
                    else
                        Wrap(Add(to, "p"), "em", e);
                    break;
                case "HINT" or "IMPORTANT" or "REMARK" or "ATTENTION" or "WARNING":
                    Wrap(to, "div", e, ("class", "hint"));
                    break;
                case "GRAPHIC":
                    string name = (string?)e.Attribute("LINKID") is { } link && pictures.TryGetValue(link, out string? known) ? known
                        // Not in this ISTA; some are in the WDS, without what ISTA puts before the name
                        : Prefix().Replace((string?)e.Attribute("SRC") ?? (string?)e.Attribute("GRAPHICID") ?? "", "");
                    Add(to, "img", ("src", name));
                    break;
                case "LIST":
                    // TYPE: DASH, BULLET; ARABIC, LOWERALPHA, UPPERALPHA, UPPERROMAN
                    if (e.Element("TITLE") is { } title)
                        Wrap(to, "p", title);
                    var list = Add(to, (string?)e.Attribute("TYPE") is null or "DASH" or "BULLET" ? "ul" : "ol");
                    foreach (var entry in e.Elements("LISTENTRY"))
                        Wrap(list, "li", entry);
                    break;
                case "GENERALLIST":
                    LabelledList(e, to);
                    break;
                case "TABLE":
                    foreach (var group in e.Elements("TGROUP"))
                        Table(group, to);
                    break;
                case "PLUGTABLE":
                    var plugs = NewTable(to, 70, 70, 311);
                    foreach (var row in e.Elements())
                        Cells(plugs, row.Name.LocalName == "PLUGHEADROW", row.Element("PLUGNUMBER"), row.Element("PLUGTYPE"), row.Element("PLUGDESCRIPTION"));
                    break;
                case "PINTABLE":
                    PinTable(e, to);
                    break;
                case "LEGENDTABLE":
                    var legend = NewTable(to, 70, 381);
                    foreach (var row in e.Elements("LEGENDROW"))
                        Cells(legend, false, row.Element("LEGENDNAME"), row.Element("LEGENDEXPLANATION"));
                    break;
                default:
                    Children(e, to);
                    break;
            }
        }

        /// <summary>A list with signs of its own: dashes, numbers, or words that have to be kept.</summary>
        void LabelledList(XElement source, HtmlNode to)
        {
            var entries = source.Elements("LISTELEMENT").Select(e => (Label: ((string?)e.Element("LABEL") ?? "").Trim(), Element: e)).ToList();
            bool numbered = entries.Select((e, i) => e.Label.TrimEnd('.', ')') == (i + 1).ToString()).All(n => n);
            var list = Add(to, numbered ? "ol" : "ul");
            foreach (var (label, element) in entries)
            {
                var item = Add(list, "li");
                foreach (var child in element.Elements().Where(c => c.Name.LocalName != "LABEL"))
                    Convert(child, item);
                if (!numbered && label.Any(char.IsLetterOrDigit))
                    (item.Children.FirstOrDefault(c => c.Tag == "p") ?? item).Children.Insert(0, new HtmlNode { Text = label + " " });
            }
        }

        /// <summary>Each pin has two rows; the second one is for notes and mostly empty.</summary>
        void PinTable(XElement source, HtmlNode to)
        {
            var table = NewTable(to, 34, 34, 187, 198);
            foreach (var row in source.Elements())
            {
                if (row.Name.LocalName == "PINHEADROW")
                {
                    Cells(table, true, row.Element("PINPIN"), row.Element("PINTYPE"), row.Element("PINDESCRIPTION"), row.Element("PINPORT"));
                    foreach (var (column, name) in new[] { (2, "PINTESTERDISPLAY"), (3, "PINMEASURINGHINTS") })
                    {
                        if (row.Element(name) is { } second)
                            table.Children[^1].Children[column].Children.AddRange([new HtmlNode { Tag = "br" }, new HtmlNode { Text = second.Value }]);
                    }
                }
                else if (row.Element("PINPIN") != null)
                {
                    Cells(table, false, row.Element("PINPIN"), row.Element("PINTYPE"), row.Element("PINDESCRIPTION"), row.Element("PINPORT"));
                }
                else
                {
                    Cells(table, false, null, null, row.Element("PINTESTERDISPLAY"), row.Element("PINMEASURINGHINTS"));
                }
            }
        }

        static HtmlNode NewTable(HtmlNode to, params int[] widths)
        {
            var table = Add(to, "table");
            foreach (int width in widths)
                Add(table, "col", ("width", width.ToString()));
            return table;
        }

        void Cells(HtmlNode table, bool header, params XElement?[] cells)
        {
            var row = Add(table, "tr");
            foreach (var cell in cells)
            {
                var target = Add(row, header ? "th" : "td");
                if (cell != null)
                    Children(cell, target);
            }
        }

        void Table(XElement group, HtmlNode to)
        {
            var table = Add(to, "table");
            var columns = group.Elements("COLSPEC").ToList();
            // "19.99mm", "3.5cm" or "2*": all columns of a table are in the same unit
            foreach (var column in columns)
                Add(table, "col", ("width", Number().Match((string?)column.Attribute("COLWIDTH") ?? "").Value));
            var names = columns.Select((c, i) => (Name: (string?)c.Attribute("COLNAME") ?? "", Index: i)).DistinctBy(c => c.Name).ToDictionary(c => c.Name, c => c.Index);
            foreach (string part in new[] { "THEAD", "TBODY", "TFOOT" })
            {
                foreach (var source in group.Elements(part).Elements("ROW"))
                {
                    var row = Add(table, "tr");
                    foreach (var entry in source.Elements("ENTRY"))
                    {
                        int columnSpan = names.TryGetValue((string?)entry.Attribute("NAMEST") ?? "", out int first)
                            && names.TryGetValue((string?)entry.Attribute("NAMEEND") ?? "", out int last) && last > first ? last - first + 1 : 1;
                        int rowSpan = int.TryParse((string?)entry.Attribute("MOREROWS"), out int more) ? more + 1 : 1;
                        Wrap(row, part == "THEAD" ? "th" : "td", entry, ("colspan", columnSpan.ToString()), ("rowspan", rowSpan.ToString()));
                    }
                }
            }
        }
    }

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex Number();

    [GeneratedRegex("^(?:GRA-PIX-|GRA-SYM-|--)+")]
    private static partial Regex Prefix();
}
