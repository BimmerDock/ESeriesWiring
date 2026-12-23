using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Diagrams;

public enum WireStopKind
{
    /// <summary>The wire ends at a component, usually at a pin of one of its connectors.</summary>
    Component,

    /// <summary>A plug connection in the middle of the wire.</summary>
    Connector,

    /// <summary>Wires are joined here, often with others that are in another diagram.</summary>
    Splice,

    Ground,

    /// <summary>The wire ends without anything that could be recognised.</summary>
    Open,
}

/// <summary>A place a wire comes to.</summary>
/// <param name="Code">The component, splice or ground point; null when the diagram does not name it.</param>
/// <param name="Connector">The connector the wire is plugged into, with <paramref name="Pin"/>.</param>
/// <param name="Continues">The diagram shows with an arrow that there is more in other ones.</param>
public sealed record WireStop(WireStopKind Kind, DiagramPoint Place, string? Code, string? Connector, string? Pin, bool Continues);

/// <summary>What is written beside a wire: "30&lt;76", "2.5", "RT/GN". Overviews have the signal only.</summary>
public sealed record WireLabel(string? Colours, string? Square, string? Signal);

public readonly record struct WireLine(DiagramPoint From, DiagramPoint To);

/// <summary>A piece of a wire as it is drawn, to be drawn in the colour of the wire instead.</summary>
/// <param name="Shape">The shape of the diagram it is from.</param>
/// <param name="Colours">The wire first, then its stripes; null where the diagram does not tell them.</param>
/// <param name="CornerFrom">Another piece goes on from this end at a right angle.</param>
public sealed record WirePiece(int Shape, DiagramPoint From, DiagramPoint To, double Width, IReadOnlyList<WireColour>? Colours, bool CornerFrom, bool CornerTo);

/// <summary>The colours of the wire right beside a pin or splice.</summary>
/// <param name="AllKnown">False when the diagram does not write the colour beside each of its pieces there.</param>
public sealed record WireColoursAt(IReadOnlySet<string> Colours, bool AllKnown);

/// <summary>Everything that is connected by wires, plug connections and splices, from component to component.</summary>
/// <param name="Joints">The points at which the wire can be found again in other diagrams. Not the ground: half of the car is connected to it.</param>
public sealed record Wire(IReadOnlyList<WireLine> Lines, IReadOnlyList<WireLabel> Labels, IReadOnlyList<WireStop> Stops, IReadOnlyDictionary<WireJoint, WireColoursAt> Joints)
{
    /// <summary>
    /// The points at which this is the same wire as one of another diagram; none when it is not. The same pin alone does
    /// not say it: with another engine or after a change it can have another wire, and that one has another colour.
    /// </summary>
    public IReadOnlyList<WireJoint> SharedWith(Wire other) => Joints.Where(j => other.Joints.TryGetValue(j.Key, out var there) && IsSame(j.Value, there, other)).Select(j => j.Key).ToList();

    bool IsSame(WireColoursAt here, WireColoursAt there, Wire other)
    {
        if (here.Colours.Overlaps(there.Colours))
            return true;
        if (here.AllKnown && there.AllKnown)
            return false;
        // Written farther along the wire, or not at all
        return Labels.Count == 0 || other.Labels.Count == 0 || Labels.Any(l => other.Labels.Any(o => l.Colours != null && l.Colours == o.Colours || l.Signal != null && l.Signal == o.Signal));
    }

    /// <summary>The same wire may be drawn in several pieces: for other equipment, or because it goes on at another place.</summary>
    public static Wire Join(IReadOnlyList<Wire> pieces) => pieces.Count == 1 ? pieces[0]
        : new Wire(pieces.SelectMany(p => p.Lines).ToList(), pieces.SelectMany(p => p.Labels).ToList(), pieces.SelectMany(p => p.Stops).ToList(),
            pieces.SelectMany(p => p.Joints).GroupBy(j => j.Key, j => j.Value).ToDictionary(g => g.Key, Join));

    internal static WireColoursAt Join(IEnumerable<WireColoursAt> places)
    {
        var all = places.ToList();
        return new WireColoursAt(all.SelectMany(p => p.Colours).ToHashSet(), all.TrueForAll(p => p.AllKnown));
    }
}

/// <summary>The one wire that is plugged into a pin, unlike a <see cref="Wire"/>, which goes on behind splices.</summary>
/// <param name="Labels">What is written beside it, as near to the pin as there is something.</param>
/// <param name="Through">The plug connections in the middle of it, in their order.</param>
/// <param name="Ends">The first component, splice or ground point it comes to; several when it branches without a splice.</param>
public sealed record WirePath(IReadOnlyList<WireLabel> Labels, IReadOnlyList<WireStop> Through, IReadOnlyList<WireStop> Ends);

/// <summary>A pin of a connector, or a splice (without a pin).</summary>
public sealed record WireJoint(string Code, string? Pin)
{
    public static WireJoint? Of(WireStop stop) => stop switch
    {
        { Kind: WireStopKind.Splice, Code: { } code } => new(code, null),
        { Connector: { } connector, Pin: { } pin } => new(connector, pin),
        _ => null,
    };

    public override string ToString() => Pin == null ? Code : $"{Code}/{Pin}";
}

/// <summary>
/// Finds the wires of a diagram. The files hold only lines and texts, but they are all drawn after the same rules: wires are
/// the thickest lines, a small arc is a pin, a dot is a splice, a grey area a component, and names are at its right.
/// </summary>
public sealed partial class WireMap
{
    /// <summary>The height of the wire labels: all distances are in proportion to it, in both kinds of diagrams.</summary>
    readonly double unit;

    readonly Diagram diagram;
    readonly List<WireLine> lines = [];
    readonly List<WireLine> links = [];
    readonly List<DiagramPoint> pins = [];
    readonly List<DiagramPoint> bars = [];
    readonly List<Box> components = [];
    readonly List<Box> arrows = [];
    readonly List<DiagramPoint> dots = [];
    readonly List<DiagramPoint> rings = [];
    readonly List<(double X, double Y, string Code)> codes = [];
    readonly List<(double X, double Y, string Text)> texts = [];

    readonly List<DiagramPoint> nodes = [];
    readonly List<List<int>> edges = [];
    readonly Dictionary<int, WireStop> stops = [];

    /// <summary>The colours written beside the piece between two neighbouring nodes (the lower number first).</summary>
    readonly Dictionary<(int, int), HashSet<string>> colours = [];

    /// <summary>The same with everything that is written there.</summary>
    readonly Dictionary<(int, int), HashSet<WireLabel>> labels = [];

    /// <summary>The thick lines as the file has them, with their dashes.</summary>
    readonly List<(int Shape, WireLine Line, double Width, double[]? Dash)> drawn = [];

    /// <summary>Shapes that have something else than open thick lines.</summary>
    readonly HashSet<int> mixed = [];

    readonly Lazy<IReadOnlyList<WirePiece>> pieces;

    readonly record struct Box(double Left, double Top, double Right, double Bottom)
    {
        public double Width => Right - Left;

        public double Height => Bottom - Top;

        public DiagramPoint Centre => new((Left + Right) / 2, (Top + Bottom) / 2);

        public double DistanceTo(DiagramPoint p) => Math.Max(Math.Max(Left - p.X, p.X - Right), Math.Max(Top - p.Y, p.Y - Bottom));
    }

    static readonly ConditionalWeakTable<Diagram, WireMap> Maps = [];

    /// <summary>The wires of a diagram; they are searched for only once.</summary>
    public static WireMap Of(Diagram diagram) => Maps.GetValue(diagram, static d => new WireMap(d));

    WireMap(Diagram diagram)
    {
        this.diagram = diagram;
        unit = LetterHeight(diagram);
        pieces = new(ColourPieces);
        if (diagram.IsBusDiagram)
            return;
        ReadTexts();
        ReadShapes();
        if (lines.Count == 0)
            return;
        Connect();
        Wires = Collect();
    }

    public IReadOnlyList<Wire> Wires { get; } = [];

    /// <summary>All of the lines of those shapes that show at least one wire of which the colour is known.</summary>
    public IReadOnlyList<WirePiece> Pieces => pieces.Value;

    /// <summary>The height of the letters, as a measure of the diagram.</summary>
    public double Unit => unit;

    /// <summary>The wire at a place, or the nearest one that is not farther away than <paramref name="reach"/>.</summary>
    public Wire? WireAt(double x, double y, double reach)
    {
        var place = new DiagramPoint(x, y);
        return Wires.Select(w => (Wire: w, Distance: w.Lines.Min(l => Distance(place, l)))).Where(w => w.Distance <= reach).OrderBy(w => w.Distance).FirstOrDefault().Wire;
    }

    /// <summary>The wire of another diagram in this one; null when it is not here.</summary>
    /// <param name="anyColour">For another edition of the same diagram, where the colour may have been corrected.</param>
    public Wire? Find(Wire other, bool anyColour = false)
    {
        var same = Wires.Where(w => anyColour ? w.Joints.Keys.Any(other.Joints.ContainsKey) : w.SharedWith(other).Count > 0).ToList();
        return same.Count == 0 ? null : Wire.Join(same);
    }

    /// <summary>Follows the wire from a pin (one of its <see cref="Wire.Stops"/>) as far as the next splice or component.</summary>
    public WirePath PathFrom(WireStop start)
    {
        var (labels, through, ends) = (new List<WireLabel>(), new List<WireStop>(), new List<WireStop>());
        int labelled = int.MaxValue;
        var seen = stops.Where(s => s.Value == start).Select(s => s.Key).ToHashSet();
        // The number of plug connections before a piece: the nearest one that is labelled counts
        var open = new Queue<(int From, int To, int Section)>(seen.SelectMany(n => edges[n].Select(to => (n, to, 0))).ToList());
        while (open.TryDequeue(out var step))
        {
            if (this.labels.TryGetValue((Math.Min(step.From, step.To), Math.Max(step.From, step.To)), out var written) && step.Section <= labelled)
            {
                labelled = step.Section;
                labels.AddRange(written.Except(labels).ToList());
            }
            if (!seen.Add(step.To))
                continue;
            int section = step.Section;
            if (stops.TryGetValue(step.To, out var stop))
            {
                if (stop.Kind != WireStopKind.Connector)
                {
                    if (!ends.Contains(stop))
                        ends.Add(stop);
                    continue;
                }
                section++;
                if (!through.Contains(stop))
                    through.Add(stop);
            }
            foreach (int next in edges[step.To].Where(n => n != step.From))
                open.Enqueue((step.To, next, section));
        }
        return new WirePath(labels, through, ends);
    }

    static double LetterHeight(Diagram diagram)
    {
        var labels = diagram.Texts.Where(t => WireColours.Parse(t.Runs[0].Text) != null).Select(t => t.Size).ToList();
        if (labels.Count == 0)
            labels = diagram.Texts.Select(t => t.Size).ToList();
        if (labels.Count == 0)
            return 42;
        labels.Sort();
        return labels[labels.Count / 2];
    }

    void ReadTexts()
    {
        foreach (var text in diagram.Texts)
        {
            // Measured to the middle of the letters
            double y = text.Y - text.Size * 0.36;
            if (text.Runs.FirstOrDefault(r => r.Code != null)?.Code is { } code)
                codes.Add((text.X, y, code));
            else
                texts.Add((text.X, y, text.Text.Trim()));
        }
    }

    void ReadShapes()
    {
        for (int index = 0; index < diagram.Shapes.Count; index++)
        {
            var shape = diagram.Shapes[index];
            if (shape.Fill != null || shape.Opacity < 1)
                mixed.Add(index);
            var strokes = PathReader.Read(shape.Path, shape.Matrix);
            if (shape.Fill != null && strokes.Count > 0)
            {
                var box = BoxOf(strokes.SelectMany(s => s));
                if (IsGrey(shape.Fill) && box.Width > unit * 1.5 && box.Height > unit)
                    components.Add(box);
            }
            if (shape.Stroke == null)
                continue;
            double scale = shape.Matrix is { } m ? Math.Sqrt(Math.Abs(m[0] * m[3] - m[1] * m[2])) : 1, width = shape.StrokeWidth * scale;
            double[]? dash = shape.Dash?.Select(d => d * scale).ToArray();
            bool thick = width >= unit * 0.3, dashed = shape.Dash != null;
            foreach (var stroke in strokes)
            {
                var box = BoxOf(stroke);
                if (!dashed && ReadSign(box, stroke))
                {
                    mixed.Add(index);
                    continue;
                }
                if (thick)
                {
                    // A closed thick outline is a frame, not a wire
                    if (stroke.Count > 3 && Near(stroke[0], stroke[^1], 0.1))
                    {
                        mixed.Add(index);
                        continue;
                    }
                    for (int i = 1; i < stroke.Count; i++)
                    {
                        var line = new WireLine(stroke[i - 1], stroke[i]);
                        drawn.Add((index, line, width, dash));
                        if (!Near(line.From, line.To, 0.02))
                            lines.Add(line);
                    }
                    continue;
                }
                mixed.Add(index);
                bool flat = box.Height < unit * 0.05;
                if (stroke.Count == 2 && flat && !dashed && box.Width > unit * 1.2)
                    links.Add(new WireLine(stroke[0], stroke[1]));
                else if (stroke.Count == 2 && flat && width > unit * 0.15 && box.Width > unit * 0.4)
                    bars.Add(box.Centre);
                else if (stroke.Count > 4 && shape.Fill == null && IsPin(box, stroke))
                    pins.Add(box.Centre);
            }
        }
        JoinDashes();
        JoinAreas();
        // Thick lines of the symbols inside a component
        lines.RemoveAll(l => components.Any(c => c.DistanceTo(l.From) < -unit * 0.1 && c.DistanceTo(l.To) < -unit * 0.1));
    }

    /// <summary>The closed outlines: the old diagrams have them hatched, the new ones filled.</summary>
    bool ReadSign(Box box, List<DiagramPoint> stroke)
    {
        if (stroke.Count < 3 || !Near(stroke[0], stroke[^1], 0.1))
            return false;
        double wide = Math.Max(box.Width, box.Height) / unit, narrow = Math.Min(box.Width, box.Height) / unit;
        // A circle from the new diagrams comes as its left and right end only
        bool round = stroke.Count > 7 && narrow > wide * 0.8 || stroke.Count is 3 or 4 && narrow < 0.01;
        if (round && wide is > 0.15 and < 0.55)
            dots.Add(box.Centre);
        else if (round && wide < 0.95)
            rings.Add(box.Centre);
        else if (stroke.Count == 4 && narrow > 0.6 && wide < 1.3)
            arrows.Add(box);
        else if (stroke.Count == 5 && narrow is > 0.2 and < 0.42 && wide > 0.5)
            // The piece of wire between a component and the plug connection beside it
            lines.Add(box.Width < box.Height ? new WireLine(new(box.Centre.X, box.Top), new(box.Centre.X, box.Bottom)) : new WireLine(new(box.Left, box.Centre.Y), new(box.Right, box.Centre.Y)));
        else
            return false;
        return true;
    }

    /// <summary>The half circle of a plug connection, open above or below (or at a side, where the wire is horizontal).</summary>
    bool IsPin(Box box, List<DiagramPoint> stroke)
    {
        double wide = Math.Max(box.Width, box.Height) / unit, narrow = Math.Min(box.Width, box.Height) / unit;
        return wide is > 0.45 and < 0.95 && narrow is > 0.15 and < 0.6 && !Near(stroke[0], stroke[^1], 0.3);
    }

    /// <summary>The old diagrams have dashed wires as many short pieces.</summary>
    void JoinDashes()
    {
        for (int i = lines.Count - 1; i > 0; i--)
        {
            var (a, b) = (lines[i - 1], lines[i]);
            double gap = Length(a.To, b.From), first = Length(a.From, a.To), second = Length(b.From, b.To);
            if (gap > unit * 0.1 && gap < unit * 0.9 && Math.Min(first, second) < unit * 0.95 && Straight(a.From, a.To, b.From) && Straight(a.From, b.From, b.To))
            {
                lines[i - 1] = new WireLine(a.From, b.To);
                lines.RemoveAt(i);
            }
        }
    }

    /// <summary>A very wide component is filled in several pieces.</summary>
    void JoinAreas()
    {
        for (int i = 0; i < components.Count; i++)
        {
            for (int j = components.Count - 1; j > i; j--)
            {
                var (a, b) = (components[i], components[j]);
                if (Math.Abs(a.Top - b.Top) > unit * 0.1 || Math.Abs(a.Bottom - b.Bottom) > unit * 0.1 || b.Left > a.Right + unit * 0.1 || a.Left > b.Right + unit * 0.1)
                    continue;
                components[i] = new Box(Math.Min(a.Left, b.Left), a.Top, Math.Max(a.Right, b.Right), a.Bottom);
                components.RemoveAt(j);
                // It may reach one now that it did not touch before
                j = components.Count;
            }
        }
    }

    void Connect()
    {
        foreach (var line in lines)
        {
            NodeAt(line.From);
            NodeAt(line.To);
        }
        // Some wires go on behind their plug connections
        var through = pins.Where(p => lines.Any(l => Distance(p, l) < unit * 0.2 && !Near(p, l.From, 0.6) && !Near(p, l.To, 0.6))).ToList();
        foreach (var dot in dots.Where(d => lines.Any(l => Distance(d, l) < unit * 0.1)))
            NodeAt(dot);
        foreach (var pin in through)
            stops[NodeAt(pin)] = new WireStop(WireStopKind.Connector, pin, null, ConnectorOf(pin), PinNumber(pin), false);
        foreach (var line in lines)
        {
            // Ends of other wires on the way belong to it; wires that only cross each other do not
            var on = Enumerable.Range(0, nodes.Count).Where(n => Distance(nodes[n], line) < unit * 0.2)
                .OrderBy(n => Length(line.From, nodes[n])).ToList();
            for (int i = 1; i < on.Count; i++)
                Join(on[i - 1], on[i]);
        }

        var splices = new Dictionary<string, int>();
        var free = new List<int>();
        for (int n = 0; n < nodes.Count; n++)
        {
            if (edges[n].Count == 1)
                free.Add(n);
        }
        FindPins(free);
        foreach (int n in free.Where(n => !stops.ContainsKey(n)))
            stops[n] = Describe(n);
        for (int n = 0; n < nodes.Count; n++)
        {
            if (!stops.ContainsKey(n) && HasDot(nodes[n]))
                stops[n] = new WireStop(WireStopKind.Splice, nodes[n], CodeBeside(nodes[n]), null, null, false);
        }
        TakeArrows();
        JoinVariants();
        foreach (var link in links)
        {
            var on = JointsOn(link);
            for (int i = 1; i < on.Count; i++)
                Join(on[i - 1], on[i]);
        }
        // The same splice can be drawn at several places
        foreach (var (n, stop) in stops.Where(s => s.Value is { Kind: WireStopKind.Splice, Code: not null }).OrderBy(s => s.Key).ToList())
        {
            if (!splices.TryAdd(stop.Code!, n))
                Join(splices[stop.Code!], n);
        }
    }

    bool IsJoint(int n) => stops.TryGetValue(n, out var stop) && stop.Kind is WireStopKind.Splice or WireStopKind.Open;

    /// <summary>A pin is at the end of a wire; where two wires meet at one, the plug connection is in the middle of the wire.</summary>
    void FindPins(List<int> free)
    {
        foreach (var pin in pins)
        {
            if (stops.Values.Any(s => s.Place == pin))
                continue;
            var ends = free.Where(n => !stops.ContainsKey(n) && Near(nodes[n], pin, 0.8) && IsInLine(nodes[n], pin)).OrderBy(n => Length(nodes[n], pin)).ToList();
            if (ends.Count == 0)
                continue;
            string? number = PinNumber(pin), connector = ConnectorOf(pin, number == null ? unit * 3 : double.MaxValue);
            int other = ends.Skip(1).FirstOrDefault(n => Opposite(ends[0], n), -1);
            if (other >= 0)
            {
                // Two nodes, one stop: the second node leads to it
                stops[ends[0]] = new WireStop(WireStopKind.Connector, pin, null, connector, number, false);
                stops[other] = stops[ends[0]];
                Join(ends[0], other);
            }
            else if (ComponentAt(pin) is { } component)
            {
                stops[ends[0]] = new WireStop(WireStopKind.Component, pin, component.Length == 0 ? null : component, connector, number, false);
            }
            else if (connector != null)
            {
                stops[ends[0]] = new WireStop(WireStopKind.Connector, pin, null, connector, number, false);
            }
        }
    }

    /// <summary>The pin has to be where the wire would go on.</summary>
    bool IsInLine(DiagramPoint end, DiagramPoint pin) => Math.Min(Math.Abs(end.X - pin.X), Math.Abs(end.Y - pin.Y)) < unit * 0.2;

    /// <summary>
    /// A bracket splits a diagram by equipment ("with adaptive headlight"): the wires end above it and go on below. Only
    /// those exactly below each other are surely the same.
    /// </summary>
    void JoinVariants()
    {
        var open = stops.Where(s => s.Value.Kind == WireStopKind.Open && edges[s.Key].Count == 1).Select(s => s.Key).OrderBy(n => nodes[n].Y).ToList();
        foreach (int upper in open)
        {
            int lower = open.FirstOrDefault(n => nodes[n].Y > nodes[upper].Y && nodes[n].Y - nodes[upper].Y < unit * 3 && stops.ContainsKey(upper) && stops.ContainsKey(n) && Opposite(upper, n), -1);
            if (lower < 0)
                continue;
            stops.Remove(upper);
            stops.Remove(lower);
            Join(upper, lower);
        }
    }

    /// <summary>One wire comes from above and the other from below (or from the left and the right).</summary>
    bool Opposite(int a, int b)
    {
        var (from, to) = (nodes[edges[a][0]], nodes[edges[b][0]]);
        return Straight(from, nodes[a], nodes[b]) && Straight(nodes[a], nodes[b], to)
            && (nodes[a].X - from.X) * (to.X - nodes[b].X) + (nodes[a].Y - from.Y) * (to.Y - nodes[b].Y) > 0;
    }

    /// <summary>An end without a pin.</summary>
    WireStop Describe(int n)
    {
        var place = nodes[n];
        if (bars.Any(b => Math.Abs(b.X - place.X) < unit * 0.3 && Math.Abs(b.Y - place.Y) < unit) && dots.Any(d => Near(d, place, 0.7)))
            return new WireStop(WireStopKind.Ground, place, CodeBeside(place), null, null, false);
        if (HasDot(place))
            return new WireStop(WireStopKind.Splice, place, CodeBeside(place), null, null, false);
        if (ComponentAt(place) is { } component)
            // Screwed on instead of plugged in: a ring with the name of the terminal beside it
            return new WireStop(WireStopKind.Component, place, component.Length == 0 ? null : component, rings.Any(r => Near(r, place, 1)) ? ConnectorOf(place, unit * 3) : null, null, false);
        return new WireStop(WireStopKind.Open, place, CodeBeside(place), null, null, false);
    }

    /// <summary>An arrow says that a splice has more wires in other diagrams: it is not a stop of its own.</summary>
    void TakeArrows()
    {
        foreach (var (n, stop) in stops.Where(s => s.Value.Kind is WireStopKind.Open or WireStopKind.Splice).ToList())
        {
            if (edges[n].Count != 1 || !arrows.Any(a => a.DistanceTo(stop.Place) < unit * 0.4))
                continue;
            int origin = edges[n][0];
            stops.Remove(n);
            stops[origin] = stops.TryGetValue(origin, out var splice) ? splice with { Continues = true }
                : new WireStop(WireStopKind.Splice, nodes[origin], CodeBeside(nodes[origin]), null, null, true);
        }
    }

    bool HasDot(DiagramPoint place) => dots.Any(d => Near(d, place, 0.35));

    /// <summary>The name of a splice or ground point is above it, to the right.</summary>
    string? CodeBeside(DiagramPoint place) => codes.Where(c => c.X > place.X && c.X < place.X + unit * 1.6 && c.Y > place.Y - unit * 1.8 && c.Y < place.Y + unit * 0.6)
        .OrderBy(c => Length(place, new(c.X, c.Y))).Select(c => c.Code).FirstOrDefault();

    /// <summary>Pins of one connector are in a row, and its name follows after the last of them.</summary>
    string? ConnectorOf(DiagramPoint pin, double reach = double.MaxValue) =>
        codes.Where(c => c.X > pin.X && c.X - pin.X < reach && Math.Abs(c.Y - pin.Y) < unit).OrderBy(c => c.X).Select(c => c.Code).FirstOrDefault(c => c.StartsWith('X') || c.Contains('*'));

    string? PinNumber(DiagramPoint pin) =>
        texts.Where(t => t.X < pin.X && t.X > pin.X - unit * 3.2 && Math.Abs(t.Y - pin.Y) < unit && t.Text.Length <= 5).OrderByDescending(t => t.X).Select(t => t.Text).FirstOrDefault();

    /// <summary>The code of the component at the end of a wire; empty when it has none, null when there is no component.</summary>
    string? ComponentAt(DiagramPoint place)
    {
        // Parts drawn inside a component are components of their own only if the wire ends at them
        var found = components.Where(c => c.DistanceTo(place) < unit * 0.9).OrderByDescending(c => c.Width * c.Height).ToList();
        if (found.Count == 0)
            return null;
        var box = found[0];
        return codes.Where(c => c.X > box.Right - unit * 0.2 && c.X < box.Right + unit * 2 && c.Y > box.Top - unit && c.Y < Math.Max(box.Top + unit * 1.8, box.Bottom))
            .OrderBy(c => Math.Abs(c.Y - box.Top - unit * 0.6) + Math.Abs(c.X - box.Right)).Select(c => c.Code).FirstOrDefault() ?? "";
    }

    List<Wire> Collect()
    {
        var wires = new List<Wire>();
        var seen = new HashSet<int>();
        var wireOf = new int[nodes.Count];
        var found = new List<List<WireStop>>();
        // From the top: there are the fuses, and so a wire is followed from the supply on
        foreach (int start in Enumerable.Range(0, nodes.Count).OrderBy(n => edges[n].Count > 1).ThenBy(n => Math.Round(nodes[n].Y / unit)).ThenBy(n => nodes[n].X))
        {
            if (seen.Contains(start))
                continue;
            var onWay = new List<WireStop>();
            var open = new Stack<int>([start]);
            while (open.TryPop(out int n))
            {
                if (!seen.Add(n))
                    continue;
                wireOf[n] = found.Count;
                if (stops.TryGetValue(n, out var stop) && !onWay.Any(s => Same(s, stop)))
                    onWay.Add(stop);
                foreach (int next in edges[n].OrderByDescending(e => nodes[e].Y))
                    open.Push(next);
            }
            found.Add(onWay);
        }
        foreach (var onWay in found.Where(f => f.Any(s => s.Kind != WireStopKind.Open)))
            onWay.RemoveAll(s => s is { Kind: WireStopKind.Splice, Code: null, Continues: false });
        var lists = found.Select(_ => new List<WireLine>()).ToList();
        foreach (var line in lines)
            lists[wireOf[NodeAt(line.From)]].Add(line);
        // The connections between two wires are shown with them
        for (int n = 0; n < nodes.Count; n++)
            foreach (int other in edges[n].Where(e => e > n && IsBridge(n, e)))
                lists[wireOf[n]].Add(new WireLine(nodes[n], nodes[other]));
        var labels = FindLabels(line => wireOf[NodeAt(line.From)], found.Count);
        for (int i = 0; i < found.Count; i++)
        {
            int wire = i;
            var joints = stops.Where(s => wireOf[s.Key] == wire).Select(s => (Joint: WireJoint.Of(s.Value), Node: s.Key)).Where(s => s.Joint != null)
                .GroupBy(s => s.Joint!, s => ColoursAt(s.Node)).ToDictionary(g => g.Key, Wire.Join);
            wires.Add(new Wire(lists[i], labels[i], found[i], joints));
        }
        return wires;

        static bool Same(WireStop a, WireStop b) => a.Place == b.Place || a.Kind == b.Kind && a.Code == b.Code && a.Connector == b.Connector && a.Pin == b.Pin && (a.Code ?? a.Connector) != null;
    }

    /// <summary>A plug connection or the thin line between two dots, not the same splice drawn elsewhere.</summary>
    bool IsBridge(int a, int b) =>
        !lines.Any(l => Distance(nodes[a], l) < unit * 0.2 && Distance(nodes[b], l) < unit * 0.2)
        && (Near(nodes[a], nodes[b], 3) || Math.Abs(nodes[a].Y - nodes[b].Y) < unit * 0.2 && links.Any(l => JointsOn(l) is var on && on.Contains(a) && on.Contains(b)));

    /// <summary>The colours of the pieces that begin at a stop, each up to the next one.</summary>
    WireColoursAt ColoursAt(int stop)
    {
        var all = new HashSet<string>();
        bool known = true;
        foreach (int next in edges[stop].Where(n => !IsBridge(stop, n)))
        {
            var piece = new HashSet<string>();
            var seen = new HashSet<int> { stop };
            bool arrives = false;
            var open = new Stack<(int From, int To)>([(stop, next)]);
            while (open.TryPop(out var step))
            {
                if (colours.TryGetValue((Math.Min(step.From, step.To), Math.Max(step.From, step.To)), out var written))
                    piece.UnionWith(written);
                if (!seen.Add(step.To))
                    continue;
                if (stops.ContainsKey(step.To))
                    arrives = true;
                else
                    foreach (int n in edges[step.To].Where(n => n != step.From))
                        open.Push((step.To, n));
            }
            // The short end with an arrow has no colour of its own
            known &= piece.Count > 0 || !arrives;
            all.UnionWith(piece);
        }
        return new WireColoursAt(all, known);
    }

    /// <summary>Each piece with one colour beside it has it as far as the next pin or splice.</summary>
    Dictionary<(int, int), string> SpreadColours()
    {
        var result = new Dictionary<(int, int), string>();
        var seen = new HashSet<(int, int)>();
        foreach (var (first, _) in colours)
        {
            if (!seen.Add(first))
                continue;
            var section = new List<(int A, int B)> { first };
            for (int i = 0; i < section.Count; i++)
            {
                foreach (int end in new[] { section[i].A, section[i].B }.Where(n => !stops.ContainsKey(n)))
                    foreach (int next in edges[end])
                        if (seen.Add((Math.Min(end, next), Math.Max(end, next))))
                            section.Add((Math.Min(end, next), Math.Max(end, next)));
            }
            var written = section.SelectMany(s => colours.GetValueOrDefault(s, [])).Distinct().ToList();
            foreach (var piece in section)
            {
                // Where it changes on the way, only the pieces that have their own are sure
                var here = written.Count == 1 ? written : colours.GetValueOrDefault(piece, []).ToList();
                if (here.Count == 1)
                    result[piece] = here[0];
            }
        }
        return result;
    }

    List<WirePiece> ColourPieces()
    {
        var known = SpreadColours().Select(p => (From: nodes[p.Key.Item1], To: nodes[p.Key.Item2], Colours: WireColours.Parse(p.Value)!)).ToList();
        var result = new List<WirePiece>();
        foreach (var shape in drawn.Where(d => !mixed.Contains(d.Shape)).GroupBy(d => d.Shape))
        {
            var parts = new List<WirePiece>();
            foreach (var (index, line, width, dash) in shape)
            {
                double length = Length(line.From, line.To);
                if (length == 0)
                    continue;
                // How far along the line the colours are known
                var spans = known.Select(k => (Start: Along(line, k.From), End: Along(line, k.To), k)).Where(s => s.Start != null && s.End != null)
                    .Select(s => (Start: Math.Min(s.Start!.Value, s.End!.Value), End: Math.Max(s.Start!.Value, s.End!.Value), s.k.Colours))
                    .Where(s => s.End > unit * 0.05 && s.Start < length - unit * 0.05 && s.End - s.Start > unit * 0.05).OrderBy(s => s.Start).ToList();
                double at = 0;
                foreach (var (from, to, here) in spans)
                {
                    double start = Math.Max(at, from < unit * 0.25 ? 0 : from), end = to > length - unit * 0.25 ? length : to;
                    if (end <= start)
                        continue;
                    Add(at, start, null);
                    Add(start, end, here);
                    at = end;
                }
                Add(at, length, null);

                void Add(double start, double end, IReadOnlyList<WireColour>? here)
                {
                    foreach (var (a, b) in Dashes(start, end, dash))
                        parts.Add(new WirePiece(index, At(line, a / length), At(line, b / length), width, here, here != null && a == 0 && IsCorner(line, line.From), here != null && b == length && IsCorner(line, line.To)));
                }
            }
            if (parts.Any(p => p.Colours != null))
                result.AddRange(parts);
        }
        return result;

        // The distance from the beginning; null when the place is not on the (endless) line
        double? Along(WireLine line, DiagramPoint place)
        {
            double length = Length(line.From, line.To), dx = (line.To.X - line.From.X) / length, dy = (line.To.Y - line.From.Y) / length;
            double x = place.X - line.From.X, y = place.Y - line.From.Y;
            return Math.Abs(x * dy - y * dx) < unit * 0.2 ? x * dx + y * dy : null;
        }

        bool IsCorner(WireLine line, DiagramPoint place) => drawn.Any(d => d.Line != line && (Length(d.Line.From, place) < unit * 0.05 || Length(d.Line.To, place) < unit * 0.05)
            && Math.Abs((d.Line.To.X - d.Line.From.X) * (line.To.X - line.From.X) + (d.Line.To.Y - d.Line.From.Y) * (line.To.Y - line.From.Y)) < 0.01 * Length(d.Line.From, d.Line.To) * Length(line.From, line.To));

        static DiagramPoint At(WireLine line, double part) => new(line.From.X + (line.To.X - line.From.X) * part, line.From.Y + (line.To.Y - line.From.Y) * part);
    }

    /// <summary>The visible parts between two places of a dashed line, which begins at 0.</summary>
    static IEnumerable<(double Start, double End)> Dashes(double start, double end, double[]? dash)
    {
        if (end <= start)
            yield break;
        if (dash == null || dash.Length == 0 || dash.Sum() <= 0)
        {
            yield return (start, end);
            yield break;
        }
        double at = 0;
        // With an odd number, lines and gaps change places every time
        for (int i = 0; at < end; i++)
        {
            double next = at + dash[i % dash.Length];
            if (i % 2 == 0 && next > start && at < end)
                yield return (Math.Max(at, start), Math.Min(next, end));
            at = next;
        }
    }

    void Write(WireLine line, double y, WireLabel label)
    {
        var on = Enumerable.Range(0, nodes.Count).Where(n => Distance(nodes[n], line) < unit * 0.2).OrderBy(n => nodes[n].Y).ToList();
        int below = on.FindIndex(n => nodes[n].Y > y);
        int i = below < 0 ? on.Count - 1 : Math.Max(below, 1);
        if (i < 1)
            return;
        var piece = (Math.Min(on[i - 1], on[i]), Math.Max(on[i - 1], on[i]));
        if (!colours.TryGetValue(piece, out var written))
            colours[piece] = written = [];
        written.Add(label.Colours!);
        if (!labels.TryGetValue(piece, out var all))
            labels[piece] = all = [];
        all.Add(label);
    }

    List<List<WireLabel>> FindLabels(Func<WireLine, int> wireOf, int count)
    {
        var result = Enumerable.Range(0, count).Select(_ => new List<WireLabel>()).ToList();
        var upright = lines.Where(l => Math.Abs(l.From.X - l.To.X) < unit * 0.2).ToList();
        foreach (var colour in texts.Where(t => WireColours.Parse(t.Text) != null))
        {
            var beside = upright.Where(l => l.From.X < colour.X && l.From.X > colour.X - unit * 1.6 && Math.Min(l.From.Y, l.To.Y) < colour.Y + unit * 0.3 && Math.Max(l.From.Y, l.To.Y) > colour.Y - unit * 2)
                .OrderByDescending(l => l.From.X).ToList();
            if (beside.Count == 0)
                continue;
            double x = beside[0].From.X;
            // Either all three below each other, or the cross-section on the other side of the wire
            var above = texts.Where(t => Math.Abs(t.X - colour.X) < unit * 0.3 && t.Y < colour.Y - unit * 0.3 && t.Y > colour.Y - unit * 3.4).OrderByDescending(t => t.Y).ToList();
            string? square = above.Where(t => colour.Y - t.Y < unit * 1.9 && Square().IsMatch(t.Text)).Select(t => t.Text).FirstOrDefault()
                ?? texts.Where(t => t.X < x && t.X > x - unit * 3.5 && Math.Abs(t.Y - colour.Y) < unit * 0.3 && Square().IsMatch(t.Text)).OrderByDescending(t => t.X).Select(t => t.Text).FirstOrDefault();
            string? signal = above.Where(t => !Square().IsMatch(t.Text) && WireColours.Parse(t.Text) == null).Select(t => t.Text).FirstOrDefault();
            var label = new WireLabel(colour.Text, square, signal);
            Write(beside[0], colour.Y, label);
            var own = result[wireOf(beside[0])];
            if (!own.Contains(label))
                own.Add(label);
        }
        foreach (var text in texts.Where(t => t.Text.Length is > 1 and < 14 && !t.Text.Contains(' ') && !Square().IsMatch(t.Text) && !Cable().IsMatch(t.Text)))
        {
            var beside = upright.Where(l => l.From.X < text.X - unit * 0.2 && l.From.X > text.X - unit * 1.2
                && Math.Min(l.From.Y, l.To.Y) < text.Y - unit * 0.8 && Math.Max(l.From.Y, l.To.Y) > text.Y + unit * 0.8).ToList();
            if (beside.Count > 0 && result[wireOf(beside[0])] is { } own && own.All(l => l.Colours == null) && !own.Any(l => l.Signal == text.Text))
                own.Add(new WireLabel(null, null, text.Text));
        }
        return result;
    }

    int NodeAt(DiagramPoint place)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            if (Near(nodes[i], place, 0.2))
                return i;
        }
        nodes.Add(place);
        edges.Add([]);
        return nodes.Count - 1;
    }

    /// <summary>The ends and splices on a thin line, from left to right.</summary>
    List<int> JointsOn(WireLine link)
    {
        double left = Math.Min(link.From.X, link.To.X) - unit * 0.7, right = Math.Max(link.From.X, link.To.X) + unit * 0.7;
        return Enumerable.Range(0, nodes.Count).Where(n => nodes[n].X > left && nodes[n].X < right && Math.Abs(nodes[n].Y - link.From.Y) < unit * 0.25 && IsJoint(n))
            .OrderBy(n => nodes[n].X).ToList();
    }

    void Join(int a, int b)
    {
        if (a == b || edges[a].Contains(b))
            return;
        edges[a].Add(b);
        edges[b].Add(a);
    }

    bool Near(DiagramPoint a, DiagramPoint b, double units) => Length(a, b) < unit * units;

    /// <summary>The three points are on one horizontal or vertical line.</summary>
    bool Straight(DiagramPoint a, DiagramPoint b, DiagramPoint c)
    {
        double slack = unit * 0.15;
        return Math.Abs(a.X - b.X) < slack && Math.Abs(b.X - c.X) < slack || Math.Abs(a.Y - b.Y) < slack && Math.Abs(b.Y - c.Y) < slack;
    }

    static double Length(DiagramPoint a, DiagramPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static double Distance(DiagramPoint p, WireLine line)
    {
        double dx = line.To.X - line.From.X, dy = line.To.Y - line.From.Y, square = dx * dx + dy * dy;
        double t = square == 0 ? 0 : Math.Clamp(((p.X - line.From.X) * dx + (p.Y - line.From.Y) * dy) / square, 0, 1);
        return Length(p, new(line.From.X + t * dx, line.From.Y + t * dy));
    }

    static Box BoxOf(IEnumerable<DiagramPoint> points)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var p in points)
        {
            left = Math.Min(left, p.X);
            right = Math.Max(right, p.X);
            top = Math.Min(top, p.Y);
            bottom = Math.Max(bottom, p.Y);
        }
        return new Box(left, top, right, bottom);
    }

    /// <summary>#CCCCCC or #DFDFDF: neither white paper nor black.</summary>
    static bool IsGrey(string fill) => fill.Length == 7 && fill[1..3] == fill[3..5] && fill[3..5] == fill[5..7] && fill is not ("#FFFFFF" or "#000000" or "#333333");

    [GeneratedRegex(@"^\d+([.,]\d+)?$")]
    private static partial Regex Square();

    /// <summary>The number of a whole cable with several wires.</summary>
    [GeneratedRegex(@"^W\d+\.\d+$")]
    private static partial Regex Cable();
}
