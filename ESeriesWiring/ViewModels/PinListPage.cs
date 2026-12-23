using BimmerDock.Ista;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;

namespace ESeriesWiring.ViewModels;

/// <summary>The retrofit list of a module as a page, which is shown, printed and saved like those of the library.</summary>
static class PinListPage
{
    const string KeyPrefix = "pins:";

    /// <summary>So many other components of a splice are named.</summary>
    const int MostBeyond = 4;

    const int MostDiagrams = 40;

    /// <summary>A document that is in no library: it is made when it is opened.</summary>
    public static WdsNode NodeOf(string code) => new() { Name = code, DocKey = KeyPrefix + code, Kind = DocKind.Pinout };

    /// <summary>The module when the document is such a list, otherwise null.</summary>
    public static string? CodeOf(string? docKey) => docKey?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true ? docKey[KeyPrefix.Length..] : null;

    public static WdsDocument Build(PinList list, CarCatalog car, string carText, bool isFiltered)
    {
        string name = Labels.ComponentName(car, list.Code);
        var blocks = new List<DocBlock> { new DocHeading(1, $"{list.Code} {name}".Trim()), Text($"{Loc.T("Pins.Title")} · {carText}") };
        if (list.Rows.Count == 0)
            blocks.Add(Hint(Loc.T("Pins.None")));
        else
        {
            blocks.Add(Hint(Loc.T("Pins.Hint")));
            if (!isFiltered)
                blocks.Add(Hint(Loc.T("Pins.NoFilter")));
        }
        foreach (var connector in list.Rows.GroupBy(r => r.Connector, StringComparer.OrdinalIgnoreCase))
        {
            string title = connector.Key.Length == 0 ? Loc.T("Pins.NoConnector") : list.Connectors.TryGetValue(connector.Key, out string? kind) ? $"{connector.Key} – {kind}" : connector.Key;
            blocks.Add(new DocHeading(2, title));
            var rows = new List<DocRow> { new(new[] { "Pins.Pin", "Pins.Colour", "Pins.Square", "Pins.Function", "Pins.Target", "Pins.Fuse" }.Select(k => new DocCell([Text(Loc.T(k))], true, 1, 1)).ToList()) };
            foreach (var pin in connector.GroupBy(r => r.Pin))
                rows.AddRange(pin.Select(r => Row(r, car, isOneOfSeveral: pin.Count() > 1)));
            blocks.Add(new DocTable([0.6, 1.1, 0.7, 1.9, 2.6, 1.1], rows));
        }
        if (list.Diagrams.Count > 0)
        {
            blocks.Add(new DocHeading(2, Loc.T("Pins.Diagrams", list.Diagrams.Count)));
            var names = list.Diagrams.Select(d => d.Name).Distinct().ToList();
            blocks.Add(new DocList(false, names.Take(MostDiagrams).Select(n => (IReadOnlyList<DocBlock>)[Text(n)]).ToList()));
            if (names.Count > MostDiagrams)
                blocks.Add(Text(Loc.T("Pins.More", names.Count - MostDiagrams)));
        }
        return new WdsDocument { Title = $"{list.Code} – {Loc.T("Pins.Title")}", Blocks = blocks, MinWidth = 700 };
    }

    static DocRow Row(PinRow row, CarCatalog car, bool isOneOfSeveral)
    {
        var colours = row.Colours == null ? null : WireColours.Parse(row.Colours);
        string colour = colours == null ? row.Colours ?? "" : $"{row.Colours}\n{string.Join(" / ", colours.Select(c => Loc.T("Wire." + c.Code)))}";
        var function = new[] { row.Function, string.Join(", ", row.Signals) }.Where(t => !string.IsNullOrEmpty(t));
        var targets = row.Targets.Where(t => !IsNameless(t) || row.Targets.All(IsNameless)).Select(t => Describe(t, car)).Distinct().ToList();
        // The words of the pin assignment, where no diagram shows the wire
        if (targets.Count == 0 && row.Connection != null)
            targets.Add(row.Connection);
        if (row.Beyond.Count > 0)
        {
            var codes = row.Beyond.Select(t => t.Code!).Distinct().ToList();
            targets.Add("→ " + string.Join(", ", codes.Take(MostBeyond)) + (codes.Count > MostBeyond ? $" (+{codes.Count - MostBeyond})" : ""));
        }
        if (row.Through.Count > 0)
            targets.Add(Loc.T("Pins.Through", string.Join(", ", row.Through.Select(t => t.Pin == null ? t.Connector : $"{t.Connector}/{t.Pin}").Distinct())));
        if (isOneOfSeveral && row.Diagrams.Count > 0)
            targets.Add(Loc.T("Pins.In", row.Diagrams[0].Name) + (row.Diagrams.Count > 1 ? $" (+{row.Diagrams.Count - 1})" : ""));
        return new DocRow(new[] { row.Pin.Length == 0 ? "–" : row.Pin, colour, string.Join(" / ", row.Squares), string.Join('\n', function), string.Join('\n', targets), string.Join(", ", row.Fuses) }
            .Select(t => new DocCell([Text(t)], false, 1, 1)).ToList());
    }

    static bool IsNameless(PinTarget target) => target.Code == null && target.Connector == null;

    static string Describe(PinTarget target, CarCatalog car)
    {
        string plug = target.Connector == null || target.Connector == target.Code ? "" : target.Connector;
        string pin = target.Pin == null ? plug : plug.Length == 0 ? $"/{target.Pin}" : $" {plug}/{target.Pin}";
        return target.Kind switch
        {
            WireStopKind.Splice => $"{Loc.T("Follow.Splice")} {target.Code}".Trim(),
            WireStopKind.Ground => $"{Loc.T("Follow.Ground")} {target.Code}".Trim(),
            _ => $"{target.Code}{(pin.Length > 0 && pin[0] is not (' ' or '/') ? " " : "")}{pin} {Labels.ComponentName(car, target.Code ?? "")}".Trim(),
        };
    }

    static DocParagraph Text(string text) => new([new DocInline(text)]);

    static DocParagraph Hint(string text) => new([new DocInline(text)], IsHint: true);
}
