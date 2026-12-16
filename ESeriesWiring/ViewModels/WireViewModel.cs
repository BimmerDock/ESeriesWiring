using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ESeriesWiring.Controls;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>What is written beside the wire, with its colours as a picture and in words.</summary>
public sealed record WireLabelLine(ImageSource? Swatch, string Text, string Detail);

/// <summary>A place the wire comes to.</summary>
/// <param name="Code">What a click opens; empty when it has no name.</param>
/// <param name="Connector">The connector of the component, where that has a code of its own.</param>
public sealed record WireStopLine(string Glyph, string Code, string Title, string Detail, string? Connector, string ConnectorText, DiagramPoint Place);

/// <summary>A diagram in which the wire goes on.</summary>
public sealed record WireLink(WdsNode Node, string Name, string Detail, string Through, string LeadsTo, string Place);

/// <summary>The wire that was clicked: its colours, what it connects, and the other diagrams it is in.</summary>
public sealed class WireViewModel : ObservableObject
{
    /// <summary>A supply line may be in a hundred diagrams; the ones that say most come first.</summary>
    const int FewLinks = 12;

    readonly CancellationTokenSource cancel = new();
    IReadOnlyList<WireLink> all = [];

    public WireViewModel(CarCatalog car, VehicleFilter filter, string docKey, Diagram diagram, Wire wire)
    {
        DocKey = docKey;
        Diagram = diagram;
        Wire = wire;
        Texts = wire.Labels.Distinct().OrderByDescending(l => l.Colours != null).Select(Describe).ToList();
        Stops = wire.Stops.Select(s => Describe(car, s)).OfType<WireStopLine>().DistinctBy(s => (s.Code, s.Connector, s.Title, s.ConnectorText)).ToList();
        ShowAllCommand = new RelayCommand(() =>
        {
            Links = all;
            OnLinksChanged();
        });
        _ = SearchAsync(car, filter);
    }

    public string DocKey { get; }

    public Diagram Diagram { get; }

    public Wire Wire { get; }

    public ICommand ShowAllCommand { get; }

    public IReadOnlyList<WireLabelLine> Texts { get; }

    public IReadOnlyList<WireStopLine> Stops { get; }

    public bool HasStops => Stops.Count > 0;

    /// <summary>Some diagrams end a wire without a word, or branch it for other equipment.</summary>
    public bool HasOpenEnds => Wire.Stops.Any(s => s.Kind != WireStopKind.Ground && s.Code == null && s.Connector == null);

    public bool IsSearching { get; private set; } = true;

    public IReadOnlyList<WireLink> Links { get; private set; } = [];

    public bool HasNoLinks => !IsSearching && all.Count == 0;

    public bool HasMoreLinks => Links.Count < all.Count;

    public string LinksTitle => IsSearching ? Loc.T("Follow.Diagrams") : Loc.T("Follow.Diagrams.Count", all.Count);

    public string MoreText => Loc.T("Follow.More", all.Count);

    /// <summary>The panel has been closed or shows something else.</summary>
    public void Stop() => cancel.Cancel();

    async Task SearchAsync(CarCatalog car, VehicleFilter filter)
    {
        if (LibraryService.Library is not { } library)
            return;
        try
        {
            var found = await Task.Run(() => WireFollower.Follow(library, car, filter, DocKey, Wire, cancel.Token), cancel.Token);
            all = found.Select(c => Describe(car, c)).ToList();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is AggregateException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (cancel.IsCancellationRequested)
                return;
            Log.Error($"The wire of {DocKey} cannot be followed", ex);
        }
        IsSearching = false;
        // Not a button for two or three more
        Links = all.Count > FewLinks + 3 ? all.Take(FewLinks).ToList() : all;
        OnLinksChanged();
    }

    void OnLinksChanged()
    {
        foreach (string name in new[] { nameof(IsSearching), nameof(Links), nameof(HasNoLinks), nameof(HasMoreLinks), nameof(LinksTitle), nameof(MoreText) })
            OnPropertyChanged(name);
    }

    static WireLabelLine Describe(WireLabel label)
    {
        var colours = label.Colours == null ? null : WireColours.Parse(label.Colours);
        var details = new List<string>();
        if (colours != null)
            details.Add(string.Join(" / ", colours.Select(c => Loc.T("Wire." + c.Code))));
        if (label.Square != null)
            details.Add($"{label.Square} mm²");
        if (colours != null && label.Signal != null)
            details.Add(label.Signal);
        return new WireLabelLine(colours == null ? null : Swatch(colours), label.Colours ?? label.Signal ?? "", string.Join(" · ", details));
    }

    static ImageSource Swatch(IReadOnlyList<WireColour> colours)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
            DiagramRenderer.DrawWires(dc, [new WireMark(new Point(0, 0), 44, 14, 14, colours)], 1);
        var picture = new DrawingImage(drawing);
        picture.Freeze();
        return picture;
    }

    static WireStopLine? Describe(CarCatalog car, WireStop stop)
    {
        string pin = stop.Connector == null || stop.Pin == null ? "" : PinText(stop.Connector, stop.Pin);
        string more = stop.Continues ? Loc.T("Follow.Continues") : "";
        return stop switch
        {
            { Kind: WireStopKind.Component, Code: { } code } =>
                new(Labels.ComponentGlyph, code, code, NameOf(code), stop.Connector == code ? null : stop.Connector, pin.Length > 0 ? pin : stop.Connector ?? "", stop.Place),
            { Kind: WireStopKind.Splice, Code: { } code } => new("", code, code, Join(Loc.T("Follow.Splice"), more), null, "", stop.Place),
            { Kind: WireStopKind.Ground, Code: { } code } => new("", code, code, Loc.T("Follow.Ground"), null, "", stop.Place),
            { Kind: WireStopKind.Ground } => new("\uE74B", "", Loc.T("Follow.Body"), "", null, "", stop.Place),
            { Connector: { } connector } => new(Labels.Glyph(DocKind.Connector), connector, pin.Length > 0 ? pin : connector, Join(NameOf(connector), more), null, "", stop.Place),
            _ => null,
        };

        string NameOf(string code)
        {
            string name = car.FindComponent(code).FirstOrDefault()?.Name ?? "";
            return name.StartsWith(code, StringComparison.OrdinalIgnoreCase) ? name[code.Length..].Trim() : name;
        }
    }

    static WireLink Describe(CarCatalog car, WireContinuation found)
    {
        const int most = 6;
        var split = LeafName.Split(found.Node.Name);
        string leadsTo = string.Join(", ", found.LeadsTo.Take(most)) + (found.LeadsTo.Count > most ? " …" : "");
        return new WireLink(found.Node, split.Name, split.Condition,
            Loc.T("Follow.Through", string.Join(" · ", found.Through.Take(3).Select(j => j.Pin == null ? j.Code : PinText(j.Code, j.Pin)))),
            leadsTo.Length == 0 ? "" : Loc.T("Follow.LeadsTo", leadsTo), string.Join(" › ", car.PathTo(found.Node).Select(n => n.Name)));
    }

    static string PinText(string connector, string pin) => Loc.T("Follow.Pin", connector, pin);

    static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));
}
