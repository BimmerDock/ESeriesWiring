using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>A document in the details of a component.</summary>
public sealed record ComponentLink(WdsNode Node, string Name, string Detail, NeedNote? Need)
{
    public string Glyph => Labels.Glyph(Node);

    public override string ToString() => Name;
}

/// <summary>A picture in the details: where the component is, or how its connector looks.</summary>
public sealed record ComponentPicture(WdsNode Node, string Caption, string Detail, ImageSource Picture);

/// <summary>Everything about a component of a diagram in one place: pictures, pin assignment, and the diagrams it is in.</summary>
public sealed class ComponentViewModel : ObservableObject
{
    readonly IReadOnlyList<WdsNode> documents;

    public ComponentViewModel(CarCatalog car, string code, VehicleFilter filter)
    {
        Code = code;
        var folders = car.FindComponent(code);
        Name = Labels.ComponentName(car, code);
        Mark = new MarkViewModel(car.Model.TreeCode, MarkKind.Component, code, Name);
        IsUnknown = folders.Count == 0;
        // The filter may hide everything of a component; then it is better to show all of it than nothing
        documents = car.DocumentsOf(code, filter);
        if (documents.Count == 0)
            documents = car.DocumentsOf(code, new VehicleFilter());
        // What is for other equipment comes last: the pictures are the first ones
        documents = documents.OrderBy(n => car.IsForOther(n, filter)).ToList();
        Documents = documents.Where(n => n.Kind != DocKind.Diagram).OrderBy(n => DocKinds.Order.ToList().IndexOf(n.Kind)).Select(n =>
        {
            var split = LeafName.Split(n.Name);
            string label = Labels.Kind(n.Kind);
            return new ComponentLink(n, label, split.Name.Equals(code, StringComparison.OrdinalIgnoreCase) ? split.Condition : string.Join(" · ", new[] { split.Name, split.Condition }.Where(t => t.Length > 0)), Labels.NoteOf(car, n, filter));
        }).ToList();
        Diagrams = car.DiagramsWith(code, filter).Concat(documents.Where(n => n.Kind == DocKind.Diagram)).DistinctBy(n => n.DocKey).OrderBy(n => car.IsForOther(n, filter)).Select(n =>
        {
            var split = LeafName.Split(n.Name);
            return new ComponentLink(n, split.Name, split.Condition, Labels.NoteOf(car, n, filter));
        }).ToList();
        _ = LoadPicturesAsync();
    }

    public string Code { get; }

    public string Name { get; }

    /// <summary>The diagram names it, but the car's list of components does not have it.</summary>
    public bool IsUnknown { get; }

    /// <summary>The star and the note of the component.</summary>
    public MarkViewModel Mark { get; }

    /// <summary>There are wires or pin assignments to make a list of.</summary>
    public bool HasPinList => HasDiagrams || documents.Any(d => d.Kind == DocKind.Pinout);

    public IReadOnlyList<ComponentLink> Documents { get; }

    public IReadOnlyList<ComponentLink> Diagrams { get; }

    public bool HasDiagrams => Diagrams.Count > 0;

    public string DiagramsTitle => Loc.T("Component.Diagrams", Diagrams.Count);

    public IReadOnlyList<ComponentPicture> Pictures { get; private set; } = [];

    /// <summary>The most useful document: what Ctrl+click on a code opens.</summary>
    public WdsNode? FirstDocument => Documents.FirstOrDefault()?.Node ?? Diagrams.FirstOrDefault()?.Node;

    /// <summary>The first picture of the location and of the connector.</summary>
    async Task LoadPicturesAsync()
    {
        if (LibraryService.Library is not { } library)
            return;
        var wanted = new[] { DocKind.Location, DocKind.Connector }.Select(k => documents.FirstOrDefault(n => n.Kind == k)).OfType<WdsNode>().ToList();
        Pictures = await Task.Run(() => wanted.Select(Load).OfType<ComponentPicture>().ToList());
        OnPropertyChanged(nameof(Pictures));

        ComponentPicture? Load(WdsNode node)
        {
            if (library.GetVersions(node.DocKey!).FirstOrDefault() is not { } version)
                return null;
            var image = library.ReadDocument(version).Images.FirstOrDefault();
            var picture = image == null ? null : Labels.Picture(library.ReadImage(image, version.Edition));
            return picture == null ? null : new ComponentPicture(node, Labels.Kind(node.Kind), LeafName.Split(node.Name).Condition, picture);
        }
    }
}
