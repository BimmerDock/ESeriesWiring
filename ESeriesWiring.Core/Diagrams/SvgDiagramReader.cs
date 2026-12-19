using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ESeriesWiring.Core.Diagrams;

/// <summary>
/// Reads the SVG files of WDS and ISTA. There are two kinds: the old ones (paths and texts only) and the "Antares" ones of v15
/// (also lines, rectangles, circles and symbols). Both use a small part of SVG, which is all that is supported here.
/// </summary>
public static partial class SvgDiagramReader
{
    public static Diagram Read(string svg)
    {
        using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root ?? throw new InvalidDataException("Empty SVG");
        double[] box = Numbers((string?)root.Attribute("viewBox"));
        if (box.Length != 4)
            throw new InvalidDataException("The diagram has no size");
        var diagram = new Diagram
        {
            Title = ((string?)root.Elements().FirstOrDefault(e => e.Name.LocalName == "title") ?? "").Trim(),
            X = box[0],
            Y = box[1],
            Width = box[2],
            Height = box[3],
            IsBusDiagram = root.Elements().Any(e => (string?)e.Attribute("id") == "BusGroups"),
        };
        new Walker(diagram, root).Run();
        return diagram;
    }

    /// <summary>The components and signals the diagram links to, without reading it completely (for the index of the library).</summary>
    public static IEnumerable<string> FindCodes(string svg) => LinkTag().Matches(svg).Select(m => CodeOf(WebUtility.HtmlDecode(m.Groups[1].Value))).OfType<string>().Distinct();

    /// <summary>The component or signal a link leads to: "javascript:locateTree('X114');" in WDS, just "X114" in ISTA.</summary>
    static string? CodeOf(string link) =>
        LinkTarget().Match(link) is { Success: true } target ? target.Groups[1].Value : link.Length == 0 || link.Contains(':') || link[0] == '#' ? null : link;

    sealed class Walker(Diagram diagram, XElement root)
    {
        readonly Dictionary<string, Dictionary<string, string>> classes = ReadClasses(root);
        readonly Dictionary<string, XElement> symbols = root.Descendants()
            .Where(e => e.Name.LocalName == "symbol" && e.Attribute("id") != null)
            .DistinctBy(e => (string)e.Attribute("id")!).ToDictionary(e => (string)e.Attribute("id")!);

        public void Run()
        {
            foreach (var child in root.Elements())
                Visit(child, [], null);
        }

        void Visit(XElement e, Dictionary<string, string> inherited, double[]? matrix)
        {
            var style = StyleOf(e, inherited);
            if (IsHidden(style))
                return;
            if ((string?)e.Attribute("transform") is { } transform)
                matrix = Multiply(ParseMatrix(transform), matrix);

            switch (e.Name.LocalName)
            {
                case "g":
                    foreach (var child in e.Elements())
                        Visit(child, style, matrix);
                    break;
                case "path":
                    Add((string?)e.Attribute("d"), style, matrix);
                    break;
                case "line":
                    Add(Format($"M{N(e, "x1")},{N(e, "y1")}L{N(e, "x2")},{N(e, "y2")}"), style, matrix, filled: false);
                    break;
                case "rect":
                {
                    double x = N(e, "x"), y = N(e, "y"), w = N(e, "width"), h = N(e, "height");
                    Add(Format($"M{x},{y}h{w}v{h}h{-w}z"), style, matrix);
                    break;
                }
                case "circle":
                    AddEllipse(N(e, "cx"), N(e, "cy"), N(e, "r"), N(e, "r"), style, matrix);
                    break;
                case "ellipse":
                    AddEllipse(N(e, "cx"), N(e, "cy"), N(e, "rx"), N(e, "ry"), style, matrix);
                    break;
                case "polygon":
                case "polyline":
                    if ((string?)e.Attribute("points") is { } points && points.Trim().Length > 0)
                        Add("M" + points.Trim() + (e.Name.LocalName == "polygon" ? "z" : ""), style, matrix);
                    break;
                case "use":
                    Use(e, style, matrix);
                    break;
                case "text":
                    ReadText(e, inherited);
                    break;
            }
        }

        static bool IsHidden(Dictionary<string, string> style) =>
            style.GetValueOrDefault("display") == "none" || style.GetValueOrDefault("visibility") == "hidden";

        void Add(string? path, Dictionary<string, string> style, double[]? matrix, bool filled = true)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            string? fill = filled ? Colour(style.GetValueOrDefault("fill"), "#000000") : null;
            string? stroke = Colour(style.GetValueOrDefault("stroke"), null);
            if (fill == null && stroke == null)
                return;
            double[]? dash = style.TryGetValue("stroke-dasharray", out string? d) && d != "none" ? Numbers(d) : null;
            if (dash != null && dash.All(v => v == 0))
                dash = null;
            bool round = style.GetValueOrDefault("stroke-linecap") == "round" || style.GetValueOrDefault("stroke-linejoin") == "round";
            diagram.Shapes.Add(new DiagramShape(path, fill, stroke, Number(style.GetValueOrDefault("stroke-width"), 1), round, dash,
                Number(style.GetValueOrDefault("opacity"), 1), matrix));
        }

        void AddEllipse(double cx, double cy, double rx, double ry, Dictionary<string, string> style, double[]? matrix)
        {
            if (rx > 0 && ry > 0)
                Add(Format($"M{cx - rx},{cy}a{rx},{ry} 0 1 0 {2 * rx},0a{rx},{ry} 0 1 0 {-2 * rx},0z"), style, matrix);
        }

        /// <summary>A symbol is fitted into the rectangle of the "use" element, centred (xMidYMid meet).</summary>
        void Use(XElement e, Dictionary<string, string> style, double[]? matrix)
        {
            string? href = e.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
            if (href == null || !symbols.TryGetValue(href.TrimStart('#'), out var symbol))
                return;
            double x = N(e, "x"), y = N(e, "y");
            double[] box = Numbers((string?)symbol.Attribute("viewBox"));
            if (box.Length == 4 && box[2] > 0 && box[3] > 0)
            {
                double w = e.Attribute("width") == null ? box[2] : N(e, "width"), h = e.Attribute("height") == null ? box[3] : N(e, "height");
                double scale = Math.Min(w / box[2], h / box[3]);
                double left = x + (w - box[2] * scale) / 2 - box[0] * scale, top = y + (h - box[3] * scale) / 2 - box[1] * scale;
                matrix = Multiply([scale, 0, 0, scale, left, top], matrix);
            }
            else
            {
                matrix = Multiply([1, 0, 0, 1, x, y], matrix);
            }
            foreach (var child in symbol.Elements())
                Visit(child, style, matrix);
        }

        /// <summary>
        /// A text holds tspans, each with its own position, and links inside them. A piece without a position continues
        /// the line before it.
        /// </summary>
        void ReadText(XElement text, Dictionary<string, string> inherited)
        {
            var runs = new List<DiagramRun>();
            double x = 0, y = 0, size = 0;

            Walk(text, inherited, null);
            Flush();

            void Walk(XElement e, Dictionary<string, string> outer, string? code)
            {
                var style = StyleOf(e, outer);
                if (IsHidden(style))
                    return;
                if (e.Attribute("x") != null || e.Attribute("y") != null)
                {
                    Flush();
                    x = e.Attribute("x") == null ? x : N(e, "x");
                    y = e.Attribute("y") == null ? y : N(e, "y");
                }
                // ISTA lays its own numbers over some symbols, invisibly
                if (style.TryGetValue("opacity", out string? opacity) && Number(opacity, 1) == 0)
                    return;
                if (e.Name.LocalName == "a" && e.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value is { } href)
                    code = CodeOf(href) ?? code;
                foreach (var node in e.Nodes())
                {
                    if (node is XElement child)
                    {
                        Walk(child, style, code);
                        continue;
                    }
                    if (node is not XText t)
                        continue;
                    string value = Spaces().Replace(t.Value, " ");
                    if (runs.Count == 0)
                    {
                        value = value.TrimStart();
                        size = Number(style.GetValueOrDefault("font-size"), 16);
                    }
                    if (value.Length > 0)
                        runs.Add(new DiagramRun(value, code));
                }
            }

            void Flush()
            {
                string line = string.Concat(runs.Select(r => r.Text)).Trim();
                // The old diagrams have a lone dot in tiny letters above every component name: only a trace of the conversion
                if (line.Length > 0 && !(line == "." && size < 20))
                    diagram.Texts.Add(new DiagramText(x, y, size, runs.ToArray()));
                runs.Clear();
            }
        }

        Dictionary<string, string> StyleOf(XElement e, Dictionary<string, string> inherited)
        {
            var style = new Dictionary<string, string>(inherited);
            foreach (var a in e.Attributes())
            {
                if (a.Name.LocalName is "fill" or "stroke" or "stroke-width" or "stroke-dasharray" or "stroke-linecap" or "stroke-linejoin"
                    or "display" or "visibility" or "opacity" or "font-size")
                    style[a.Name.LocalName] = a.Value.Trim();
            }
            if ((string?)e.Attribute("class") is { } name)
            {
                if (classes.TryGetValue(name, out var declared))
                    Apply(declared, style);
                if (classes.TryGetValue(e.Name.LocalName + "." + name, out declared))
                    Apply(declared, style);
            }
            if ((string?)e.Attribute("style") is { } inline)
                Apply(Declarations(inline), style);
            return style;
        }

        static void Apply(Dictionary<string, string> declared, Dictionary<string, string> style)
        {
            foreach (var (key, value) in declared)
                style[key] = value;
        }

        static Dictionary<string, Dictionary<string, string>> ReadClasses(XElement root)
        {
            // What the shared style sheet of WDS (styles/svg.css) says: every fifth diagram relies on it
            var result = new Dictionary<string, Dictionary<string, string>>
            {
                ["t1"] = new() { ["font-size"] = "31" },
                ["t2"] = new() { ["font-size"] = "42" },
                ["t3"] = new() { ["font-size"] = "12" },
                ["t4"] = new() { ["font-size"] = "42" },
            };
            foreach (var style in root.Descendants().Where(e => e.Name.LocalName == "style"))
            {
                foreach (Match rule in CssRule().Matches(CssComment().Replace(style.Value, "")))
                {
                    // "svg .t1", and in the bus diagrams both "text.default" and "rect.default"
                    string selector = rule.Groups[1].Value.Trim();
                    selector = selector[(selector.LastIndexOfAny([' ', '\t', '\r', '\n', ',', '>']) + 1)..];
                    if (selector.Contains('.'))
                        result[selector.TrimStart('.')] = Declarations(rule.Groups[2].Value);
                }
            }
            return result;
        }

        static Dictionary<string, string> Declarations(string css)
        {
            var result = new Dictionary<string, string>();
            foreach (string part in css.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon > 0)
                    result[part[..colon].Trim()] = part[(colon + 1)..].Trim();
            }
            return result;
        }
    }

    static string? Colour(string? value, string? fallback) => value?.ToLowerInvariant() switch
    {
        null or "" => fallback,
        "none" or "transparent" => null,
        "black" => "#000000",
        "white" => "#FFFFFF",
        ['#', var r, var g, var b] => $"#{r}{r}{g}{g}{b}{b}".ToUpperInvariant(),
        ['#', ..] => value.ToUpperInvariant(),
        _ => value,
    };

    static double N(XElement e, string name) => Number((string?)e.Attribute(name), 0);

    static double Number(string? text, double fallback) => Numbers(text) is [var first, ..] ? first : fallback;

    static double[] Numbers(string? text) =>
        text == null ? [] : NumberPattern().Matches(text).Select(m => double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>The diagrams only use "matrix(a b c d e f)".</summary>
    static double[] ParseMatrix(string text) => Numbers(text) is { Length: 6 } m ? m : [1, 0, 0, 1, 0, 0];

    /// <summary>First <paramref name="inner"/>, then <paramref name="outer"/> (null: identity).</summary>
    internal static double[] Multiply(double[] inner, double[]? outer)
    {
        if (outer == null)
            return inner;
        double[] a = inner, b = outer;
        return
        [
            a[0] * b[0] + a[1] * b[2], a[0] * b[1] + a[1] * b[3],
            a[2] * b[0] + a[3] * b[2], a[2] * b[1] + a[3] * b[3],
            a[4] * b[0] + a[5] * b[2] + b[4], a[4] * b[1] + a[5] * b[3] + b[5],
        ];
    }

    static string Format(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"locateTree\('([^']+)'\)")]
    private static partial Regex LinkTarget();

    [GeneratedRegex(@"<a\b[^>]*?\bxlink:href\s*=\s*""([^""]*)""")]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"([^{}]+)\{([^}]*)\}")]
    private static partial Regex CssRule();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CssComment();
}
