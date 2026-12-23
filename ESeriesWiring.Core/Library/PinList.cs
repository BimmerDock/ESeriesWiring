using System.Text.RegularExpressions;
using BimmerDock.Ista;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Library;

/// <summary>A place a wire goes to: a pin of a component, a splice or a ground point.</summary>
public sealed record PinTarget(WireStopKind Kind, string? Code, string? Connector, string? Pin);

/// <summary>A wire of a module at one of its pins. A pin has several of them when the diagrams differ, for example by equipment or build date.</summary>
/// <param name="Connector">Empty when the diagram does not name it.</param>
/// <param name="Colours">"RT/GN"; null when no diagram tells it.</param>
/// <param name="Squares">The cross-section in mm², as it is written.</param>
/// <param name="Signals">"30&lt;106", "K_CAN_H"</param>
/// <param name="Function">What the pin assignment says about the pin.</param>
/// <param name="Connection">Where it leads to, in the words of the pin assignment.</param>
/// <param name="Through">The plug connections on the way.</param>
/// <param name="Targets">Where the wire ends: the next component, splice or ground point.</param>
/// <param name="Beyond">The components that are connected to the splice at its end.</param>
/// <param name="Fuses">The fuses it is protected by.</param>
/// <param name="Diagrams">The diagrams it is from.</param>
public sealed record PinRow(string Connector, string Pin, string? Colours, IReadOnlyList<string> Squares, IReadOnlyList<string> Signals, string? Function, string? Connection,
    IReadOnlyList<PinTarget> Through, IReadOnlyList<PinTarget> Targets, IReadOnlyList<PinTarget> Beyond, IReadOnlyList<string> Fuses, IReadOnlyList<WdsNode> Diagrams);

/// <summary>All wires of one module, connector by connector: what one needs to install it in a car.</summary>
/// <param name="Connectors">What the pin assignments say about the connectors: "54-pin, black".</param>
public sealed partial record PinList(string Code, IReadOnlyList<PinRow> Rows, IReadOnlyDictionary<string, string> Connectors, IReadOnlyList<WdsNode> Diagrams, IReadOnlyList<WdsNode> Pinouts)
{
    sealed record Found(string Connector, string Pin, string? Colours, IReadOnlyList<string> Squares, IReadOnlyList<string> Signals,
        IReadOnlyList<PinTarget> Through, IReadOnlyList<PinTarget> Targets, IReadOnlyList<PinTarget> Beyond, IReadOnlyList<string> Fuses, IReadOnlyList<string> Supplies, int Diagram);

    internal sealed record Described(string Connector, string Pin, string Function, string Connection);

    /// <summary>Reads all diagrams and pin assignments that are for the car. That can be some hundred: not for the user interface thread.</summary>
    public static PinList Of(WiringLibrary library, CarCatalog car, VehicleFilter filter, string code, CancellationToken cancel)
    {
        var documents = car.DocumentsOf(code, filter).Where(n => !car.IsForOther(n, filter)).ToList();
        var diagrams = car.DiagramsWith(code, filter).Where(n => !car.IsForOther(n, filter)).Concat(documents.Where(n => n.Kind == DocKind.Diagram)).DistinctBy(n => n.DocKey).ToList();
        var wires = new IReadOnlyList<Found>[diagrams.Count];
        Parallel.For(0, diagrams.Count, new ParallelOptions { CancellationToken = cancel }, i => wires[i] = ReadDiagram(library, diagrams[i], code, i));

        var pages = documents.Where(n => n.Kind == DocKind.Pinout).ToList();
        var described = new List<Described>();
        var connectors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            cancel.ThrowIfCancellationRequested();
            if (library.GetVersions(page.DocKey!).FirstOrDefault(v => v.Edition != LibraryEdition.Manuals) is { } version && TryRead(() => library.ReadDocument(version)) is { } document)
                ReadPinout(document, described, connectors);
        }
        var rows = Merge(wires.SelectMany(w => w).ToList(), described, diagrams, car);
        return new PinList(code, rows, connectors, diagrams.Where((_, i) => wires[i].Count > 0).ToList(), described.Count > 0 ? pages : []);
    }

    /// <summary>One damaged document must not take the whole list with it.</summary>
    static T? TryRead<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return null;
        }
    }

    static IReadOnlyList<Found> ReadDiagram(WiringLibrary library, WdsNode node, string code, int index)
    {
        if (library.GetVersions(node.DocKey!).FirstOrDefault(v => v.Edition != LibraryEdition.Manuals) is not { } version || TryRead(() => library.ReadDiagram(version)) is not { } diagram)
            return [];
        var map = WireMap.Of(diagram);
        var found = new List<Found>();
        foreach (var wire in map.Wires)
        {
            foreach (var pin in wire.Stops.Where(s => s.Kind == WireStopKind.Component && IsOf(s.Code, code)))
            {
                var path = map.PathFrom(pin);
                var labels = path.Labels.Count > 0 ? path.Labels.ToList() : wire.Labels.Where(l => l.Colours == null).ToList();
                var ends = path.Ends.Where(e => e.Kind != WireStopKind.Open || e.Code != null).Select(TargetOf).Distinct().ToList();
                // Behind a splice everything else is connected; at a component the wire is over
                var beyond = ends.Exists(e => e.Kind == WireStopKind.Splice)
                    ? wire.Stops.Where(s => s != pin && s is { Kind: WireStopKind.Component, Code: not null }).Select(TargetOf).Where(t => !ends.Contains(t)).Distinct().ToList() : [];
                // Overviews name neither pin nor colour
                if (pin.Connector == null && pin.Pin == null && !labels.Exists(l => l.Colours != null))
                    continue;
                // "K--BUS", "K–BUS"
                var signals = labels.Select(l => l.Signal).OfType<string>().Select(s => s.Replace('–', '-').Replace("--", "-")).Distinct().ToList();
                var fuses = ends.Concat(beyond).Select(t => t.Code).OfType<string>().Where(c => FuseCode().IsMatch(c)).Distinct().ToList();
                var supplies = wire.Labels.Select(l => l.Signal).OfType<string>().Where(s => !s.StartsWith("31", StringComparison.Ordinal)).Select(s => SignalFuse().Match(s)).Where(m => m.Success).Select(m => "F" + m.Groups[1].Value.TrimStart('0')).Distinct().ToList();
                found.Add(new Found(pin.Connector ?? "", pin.Pin ?? "", labels.Select(l => l.Colours).FirstOrDefault(c => c != null), labels.Select(l => l.Square).OfType<string>().Distinct().ToList(), signals,
                    path.Through.Select(TargetOf).ToList(), ends, beyond, fuses, supplies, index));
            }
        }
        return found;

        static PinTarget TargetOf(WireStop stop) => new(stop.Kind, stop.Code, stop.Connector, stop.Pin);
    }

    /// <summary>A module that is drawn in several parts has the same code with a star: "A51*1B".</summary>
    static bool IsOf(string? stop, string code) => stop != null && (stop.Equals(code, StringComparison.OrdinalIgnoreCase) || stop.StartsWith(code + "*", StringComparison.OrdinalIgnoreCase));

    static IReadOnlyList<PinRow> Merge(IReadOnlyList<Found> wires, IReadOnlyList<Described> described, IReadOnlyList<WdsNode> diagrams, CarCatalog car)
    {
        var rows = new List<PinRow>();
        var pins = wires.Select(w => (w.Connector, w.Pin)).Concat(described.Select(d => (d.Connector, d.Pin))).Distinct(PinComparer.Instance);
        foreach (var (connector, pin) in pins)
        {
            var own = wires.Where(w => PinComparer.Instance.Equals((w.Connector, w.Pin), (connector, pin))).ToList();
            var texts = described.Where(d => PinComparer.Instance.Equals((d.Connector, d.Pin), (connector, pin))).ToList();
            string? function = Joined(texts.Select(t => t.Function)), connection = Joined(texts.Select(t => t.Connection));
            var written = Codes(connection).Where(c => FuseCode().IsMatch(c)).ToList();
            // Wires without a colour say nothing new next to one that has it
            var groups = own.Where(w => w.Colours != null).GroupBy(w => w.Colours!).Select(g => g.ToList()).ToList();
            var plain = own.Where(w => w.Colours == null).ToList();
            if (groups.Count == 1)
                groups[0].AddRange(plain);
            else if (groups.Count == 0 && plain.Count > 0)
                groups.Add(plain);
            if (groups.Count == 0)
                rows.Add(new PinRow(connector, pin, null, [], [], function, connection, [], [], [], Fuses([], written), []));
            foreach (var group in groups.OrderByDescending(g => g.Count))
            {
                // One diagram ends the wire at a splice, the next one shows where it goes on
                var targets = Clear(group.SelectMany(w => w.Targets));
                rows.Add(new PinRow(connector, pin, group[0].Colours, All(w => w.Squares), All(w => w.Signals), function, connection, group.SelectMany(w => w.Through).Distinct().ToList(), targets,
                    Clear(group.SelectMany(w => w.Beyond)).Where(t => !targets.Contains(t)).ToList(), Fuses(group.SelectMany(w => w.Fuses), group.SelectMany(w => w.Supplies).Concat(written)), group.Select(w => w.Diagram).Distinct().Order().Select(i => diagrams[i]).ToList()));

                // What most of the diagrams say comes first
                IReadOnlyList<string> All(Func<Found, IReadOnlyList<string>> part) => group.SelectMany(part).GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            }
        }
        return rows.OrderBy(r => r.Connector.Length == 0).ThenBy(r => r.Connector, NaturalOrder.Instance).ThenBy(r => r.Pin.Length == 0).ThenBy(r => r.Pin, NaturalOrder.Instance).ToList();

        // Where one diagram tells the pin or the name, the others that do not say nothing new
        static List<PinTarget> Clear(IEnumerable<PinTarget> targets)
        {
            var all = targets.Distinct().ToList();
            all.RemoveAll(t => t.Connector == null && all.Exists(o => o != t && o.Kind == t.Kind && (t.Code == null || o.Code == t.Code && o.Connector != null)));
            return all;
        }

        // A number behind "<" is not always a fuse
        IReadOnlyList<string> Fuses(IEnumerable<string> drawn, IEnumerable<string> written) =>
            drawn.Concat(written.Where(car.IsComponent)).Distinct(StringComparer.OrdinalIgnoreCase).Order(NaturalOrder.Instance).ToList();

        static string? Joined(IEnumerable<string> texts) => texts.Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } all ? string.Join(" / ", all) : null;
    }

    static IEnumerable<string> Codes(string? text) => text == null ? [] : AnyCode().Matches(text).Select(m => m.Value);

    /// <summary>"Pin assignments at plug connector X12", and below it a table with the columns pin, type, description and connection.</summary>
    internal static void ReadPinout(WdsDocument page, List<Described> pins, Dictionary<string, string> connectors)
    {
        string? connector = null;
        foreach (var block in page.Blocks)
        {
            if (block is DocHeading heading)
                connector = ConnectorCode().Match(heading.Text) is { Success: true } named ? named.Value : null;
            if (block is not DocTable { Rows.Count: > 1 } table)
                continue;
            var titles = table.Rows[0].Cells.Select(c => TextOf(c)).ToList();
            int description = titles.FindIndex(t => t.StartsWith("Description", StringComparison.OrdinalIgnoreCase)), connection = titles.FindIndex(t => t.StartsWith("Connection", StringComparison.OrdinalIgnoreCase));
            if (description < 0)
                continue;
            foreach (var cells in table.Rows.Skip(1).Select(r => r.Cells.Select(c => TextOf(c)).ToList()).Where(c => c.Count > description && c[0].Length > 0))
            {
                if (titles[0].Equals("Pin", StringComparison.OrdinalIgnoreCase))
                {
                    if ((connector ?? (connectors.Count == 1 ? connectors.Keys.First() : null)) is { } plug && !cells[description].Equals("Not used", StringComparison.OrdinalIgnoreCase))
                        pins.Add(new Described(plug, cells[0], cells[description], connection > 0 && connection < cells.Count ? cells[connection] : ""));
                }
                else if (ConnectorCode().Match(cells[0]) is { Success: true } code && description > 1)
                {
                    connectors.TryAdd(code.Value, cells[1]);
                }
            }
        }

        static string TextOf(DocCell cell) =>
            Spaces().Replace(string.Join(' ', cell.Blocks.OfType<DocParagraph>().Select(p => string.Concat(p.Inlines.Select(i => i.Text)))), " ").Trim();
    }

    /// <summary>Pin "01" of the one is pin "1" of the other.</summary>
    sealed class PinComparer : IEqualityComparer<(string Connector, string Pin)>
    {
        public static readonly PinComparer Instance = new();

        public bool Equals((string Connector, string Pin) a, (string Connector, string Pin) b) =>
            a.Connector.Equals(b.Connector, StringComparison.OrdinalIgnoreCase) && a.Pin.TrimStart('0').Equals(b.Pin.TrimStart('0'), StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Connector, string Pin) pin) => HashCode.Combine(pin.Connector.ToUpperInvariant(), pin.Pin.TrimStart('0').ToUpperInvariant());
    }

    /// <summary>2 before 10, X9 before X12.</summary>
    internal sealed class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new();

        public int Compare(string? a, string? b) => string.Compare(Padded(a), Padded(b), StringComparison.OrdinalIgnoreCase);

        static string Padded(string? text) => Digits().Replace(text ?? "", m => m.Value.PadLeft(8, '0'));
    }

    [GeneratedRegex(@"^F\d{1,4}[a-z]?$")]
    private static partial Regex FuseCode();

    /// <summary>"30&lt;106": terminal 30 behind fuse F106.</summary>
    [GeneratedRegex(@"<(\d{1,3})$")]
    private static partial Regex SignalFuse();

    [GeneratedRegex(@"(?<![\w*/.-])[A-Z]{1,2}\d{1,6}[a-z]?(?:\*\w+)?(?![\w*])")]
    private static partial Regex AnyCode();

    [GeneratedRegex(@"(?<!\w)(?:X\d{1,6}[a-z]?|[A-Z]{1,2}\d{1,6}[a-z]?\*\w+)(?!\w)")]
    private static partial Regex ConnectorCode();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
