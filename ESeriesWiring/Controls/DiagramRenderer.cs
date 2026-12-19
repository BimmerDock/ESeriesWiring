using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using ESeriesWiring.Core.Diagrams;

namespace ESeriesWiring.Controls;

/// <summary>A text of the diagram and where it is.</summary>
/// <param name="Code">The component it leads to.</param>
public sealed record DiagramSpot(Rect Bounds, string Text, string? Code);

/// <summary>A wire label: its colours are shown as a piece of the wire below it.</summary>
/// <param name="Place">Left end, top edge and width of that piece.</param>
/// <param name="Least">Its height where the text can be read well.</param>
/// <param name="Most">How high it can get without touching what is below.</param>
public sealed record WireMark(Point Place, double Width, double Least, double Most, IReadOnlyList<WireColour> Colours);

/// <summary>Turns a diagram into a WPF drawing, in the colours of the light or the dark theme.</summary>
public static class DiagramRenderer
{
    // The diagrams were laid out for Arial: another font would run over the lines
    static readonly Typeface Face = new("Arial");

    public static readonly Color DarkPaper = Color.FromRgb(0x20, 0x20, 0x20);
    const byte DarkInk = 0xE8;

    static readonly ConditionalWeakTable<Diagram, object> Areas = [];

    /// <summary>
    /// The size the diagram gives, and what is missing of its texts: names at the edge of some diagrams go on beyond it.
    /// </summary>
    public static Rect AreaOf(Diagram diagram) => (Rect)Areas.GetValue(diagram, static d =>
    {
        var given = new Rect(d.X, d.Y, d.Width, d.Height);
        var area = given;
        foreach (var text in d.Texts.Where(t => given.Contains(t.X, t.Y)))
        {
            var line = Format(text.Text, text.Size, Brushes.Black);
            var bounds = new Rect(text.X, text.Y - line.Baseline, line.Width, line.Height);
            if (!given.Contains(bounds))
                area.Union(Rect.Inflate(bounds, text.Size * 0.4, 0));
        }
        return area;
    });

    static FormattedText Format(string text, double size, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, 1);

    /// <param name="accent">The colour of the component codes that can be clicked.</param>
    /// <param name="paintWires">Draw the wires in their own colours, where the diagram tells them.</param>
    /// <returns>The drawing, its texts, and the wire labels for <see cref="DrawWires"/>.</returns>
    public static (Drawing Drawing, IReadOnlyList<DiagramSpot> Spots, IReadOnlyList<WireMark> Wires) Render(Diagram diagram, bool dark, Color accent, bool paintWires)
    {
        var drawing = new DrawingGroup();
        var spots = new List<DiagramSpot>();
        var labels = new List<(DiagramSpot Spot, double Baseline, double Size, IReadOnlyList<WireColour> Colours)>();
        var brushes = new Dictionary<string, Brush>();
        var accentBrush = new SolidColorBrush(accent);
        var ink = BrushOf("#000000");
        var area = AreaOf(diagram);
        var painted = (paintWires ? WireMap.Of(diagram).Pieces : []).ToLookup(p => p.Shape);
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(BrushOf("#FFFFFF"), null, area);
            for (int i = 0; i < diagram.Shapes.Count; i++)
            {
                if (painted.Contains(i))
                    PaintWires(dc, painted[i], BrushOf(diagram.Shapes[i].Stroke ?? "#000000"), dark ? LightEdgeBrush : EdgeBrush);
                else
                    DrawShape(dc, diagram.Shapes[i]);
            }
            foreach (var text in diagram.Texts)
                DrawText(dc, text);
        }
        drawing.ClipGeometry = new RectangleGeometry(area);
        drawing.Freeze();
        return (drawing, spots, labels.Select(MarkOf).ToList());

        WireMark MarkOf((DiagramSpot Spot, double Baseline, double Size, IReadOnlyList<WireColour> Colours) label)
        {
            double top = label.Baseline + label.Size * 0.14, width = Math.Max(label.Spot.Bounds.Width, label.Size * 2);
            var below = new Rect(label.Spot.Bounds.X, top, width, label.Size);
            // Capitals begin a good quarter below the top of their line
            double free = spots.Where(s => s != label.Spot && s.Bounds.Bottom > below.Bottom && s.Bounds.IntersectsWith(below))
                .Select(s => s.Bounds.Top + s.Bounds.Height * 0.18 - top).Append(label.Size * 0.8).Min();
            double least = label.Size * 0.35;
            return new WireMark(below.TopLeft, width, least, Math.Max(free, least), label.Colours);
        }

        Brush BrushOf(string colour)
        {
            if (!brushes.TryGetValue(colour, out var brush))
            {
                brush = new SolidColorBrush(ColourOf(colour, dark));
                brush.Freeze();
                brushes[colour] = brush;
            }
            return brush;
        }

        void DrawShape(DrawingContext dc, DiagramShape shape)
        {
            Geometry geometry;
            try
            {
                geometry = Geometry.Parse(shape.Path);
            }
            catch (FormatException)
            {
                // A damaged outline must not take the whole diagram with it
                return;
            }
            Pen? pen = null;
            if (shape.Stroke != null)
            {
                pen = new Pen(BrushOf(shape.Stroke), shape.StrokeWidth);
                if (shape.Round)
                {
                    pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
                    pen.LineJoin = PenLineJoin.Round;
                }
                if (shape.Dash != null && shape.StrokeWidth > 0)
                    pen.DashStyle = new DashStyle(shape.Dash.Select(d => d / shape.StrokeWidth), 0);
            }
            if (shape.Matrix is { } m)
                dc.PushTransform(new MatrixTransform(m[0], m[1], m[2], m[3], m[4], m[5]));
            if (shape.Opacity < 1)
                dc.PushOpacity(shape.Opacity);
            dc.DrawGeometry(shape.Fill == null ? null : BrushOf(shape.Fill), pen, geometry);
            if (shape.Opacity < 1)
                dc.Pop();
            if (shape.Matrix != null)
                dc.Pop();
        }

        void DrawText(DrawingContext dc, DiagramText text)
        {
            double x = text.X;
            foreach (var run in text.Runs)
            {
                var formatted = Format(run.Text, text.Size, run.Code == null ? ink : accentBrush);
                dc.DrawText(formatted, new Point(x, text.Y - formatted.Baseline));
                if (run.Text.Trim().Length > 0)
                {
                    var bounds = new Rect(x, text.Y - formatted.Baseline, formatted.Width, formatted.Height);
                    var spot = new DiagramSpot(bounds, run.Text.Trim(), run.Code);
                    spots.Add(spot);
                    if (run.Code == null && !diagram.IsBusDiagram && WireColours.Parse(run.Text) is { } colours)
                        labels.Add((spot, text.Y, text.Size, colours));
                }
                x += formatted.WidthIncludingTrailingWhitespace;
            }
        }
    }

    /// <summary>
    /// Draws a short piece of each wire below its label: the first colour all along, the others as bands across it. They are
    /// made for the zoom they are seen at, because a thin line has no colour: at least <see cref="WireThickness"/> on the
    /// screen where there is room for it.
    /// </summary>
    /// <param name="zoom">Pixels per unit of the diagram.</param>
    public static void DrawWires(DrawingContext dc, IEnumerable<WireMark> wires, double zoom)
    {
        var pens = new Dictionary<double, Pen>();
        foreach (var wire in wires)
        {
            double height = Math.Clamp(WireThickness / zoom, wire.Least, wire.Most), radius = height / 3;
            var area = new Rect(wire.Place.X, wire.Place.Y, wire.Width, height);
            var outline = new RectangleGeometry(area, radius, radius);
            dc.PushClip(outline);
            dc.DrawRectangle(Plain(wire.Colours[0]), null, area);
            int bands = (wire.Colours.Count - 1) * 2;
            double width = area.Width / (bands * 2 + 1);
            for (int i = 0; i < bands; i++)
                dc.DrawRectangle(Plain(wire.Colours[1 + i % (wire.Colours.Count - 1)]), null, new Rect(area.X + width * (1 + 2 * i), area.Y, width, area.Height));
            dc.Pop();
            // Black on dark paper and white on light paper need an edge
            double line = Math.Max(height * 0.08, 0.6 / zoom);
            if (!pens.TryGetValue(line, out var pen))
            {
                pens[line] = pen = new Pen(EdgeBrush, line);
                pen.Freeze();
            }
            dc.DrawGeometry(null, pen, outline);
        }
    }

    /// <summary>Draws the wires themselves in their colours; those that are not known stay as they were.</summary>
    static void PaintWires(DrawingContext dc, IEnumerable<WirePiece> pieces, Brush ink, Brush edge)
    {
        var all = pieces.ToList();
        foreach (var piece in all.Where(p => p.Colours == null))
            Line(piece, ink, piece.Width, 0, Length(piece));
        // All edges first, so that they do not cut through the wire where two pieces meet
        foreach (var piece in all.Where(p => p.Colours != null))
            Line(piece, edge, piece.Width * (PaintedWidth + 2 * PaintedEdge), 0, Length(piece));
        foreach (var piece in all.Where(p => p.Colours != null))
        {
            double length = Length(piece), width = piece.Width * PaintedWidth;
            Line(piece, Plain(piece.Colours![0]), width, 0, length);
            int stripes = piece.Colours.Count - 1;
            if (stripes == 0)
                continue;
            // Like below the labels: the first colour at both ends, and each of the others as often as there is room
            int bands = Math.Max(1, (int)Math.Round(length / (width * StripeDistance * stripes))) * stripes;
            double step = length / bands, band = step * 0.4;
            for (int i = 0; i < bands; i++)
                Line(piece, Plain(piece.Colours[1 + i % stripes]), width, step * (i + 0.5) - band / 2, step * (i + 0.5) + band / 2, corners: false);
        }

        void Line(WirePiece piece, Brush brush, double width, double start, double end, bool corners = true)
        {
            double length = Length(piece);
            if (length <= 0)
                return;
            var direction = new Vector(piece.To.X - piece.From.X, piece.To.Y - piece.From.Y) / length;
            var from = new Point(piece.From.X, piece.From.Y);
            // Around a corner both pieces reach as far as the outer side of the other
            if (corners && piece.CornerFrom)
                start -= width / 2;
            if (corners && piece.CornerTo)
                end += width / 2;
            var pen = new Pen(brush, width);
            pen.Freeze();
            dc.DrawLine(pen, from + direction * start, from + direction * end);
        }

        static double Length(WirePiece piece) => (new Point(piece.To.X, piece.To.Y) - new Point(piece.From.X, piece.From.Y)).Length;
    }

    /// <summary>A painted wire is wider than a black one, because a thin line has no colour.</summary>
    internal const double PaintedWidth = 1.5;

    /// <summary>Black on dark paper and white on light paper need an edge.</summary>
    const double PaintedEdge = 0.2;

    /// <summary>From one stripe to the next, in widths of the wire.</summary>
    const double StripeDistance = 4;

    const double WireThickness = 9;

    static readonly Brush EdgeBrush = Solid("#808080");
    static readonly Brush LightEdgeBrush = Solid("#A8A8A8");

    static readonly Dictionary<string, Brush> WireBrushes = WireColours.All.ToDictionary(c => c.Code, c => Solid(c.Hex));

    static Brush Plain(WireColour colour) => WireBrushes[colour.Code];

    static Brush Solid(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }

    /// <summary>In the dark theme black and white change places; greys keep their distance to the paper.</summary>
    static Color ColourOf(string text, bool dark)
    {
        Color colour;
        try
        {
            colour = (Color)ColorConverter.ConvertFromString(text);
        }
        catch (FormatException)
        {
            colour = Colors.Black;
        }
        if (!dark)
            return colour;
        return Color.FromRgb(Turn(colour.R, DarkPaper.R), Turn(colour.G, DarkPaper.G), Turn(colour.B, DarkPaper.B));

        static byte Turn(byte value, byte paper) => (byte)(DarkInk - value * (DarkInk - paper) / 255);
    }
}
