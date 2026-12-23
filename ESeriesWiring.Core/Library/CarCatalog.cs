using BimmerDock.Ista;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Library;

/// <summary>Where the words of a search were found.</summary>
public enum HitKind
{
    Component,
    Name,
    Text,
}

public sealed record CarHit(WdsNode Node, HitKind Kind);

/// <summary>The tree of one car with everything needed to move around in it: components by code, paths and search.</summary>
public sealed class CarCatalog
{
    readonly WiringLibrary library;
    readonly Dictionary<WdsNode, WdsNode> parents = [];
    readonly Dictionary<string, List<WdsNode>> components = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, WdsNode> documents = new(StringComparer.OrdinalIgnoreCase);
    readonly List<WdsNode> all = [];

    /// <param name="edition">Null: all editions together.</param>
    public CarCatalog(WiringLibrary library, LibraryModel model, int? edition)
    {
        this.library = library;
        Model = model;
        Edition = edition;
        Root = library.GetTree(model.TreeCode, edition) ?? throw new InvalidDataException($"No tree for {model.Code}");
        Index(Root);
        Engines = library.EnginesOf(model.Chassis) is { Count: > 0 } known ? known
            : all.Where(n => n.IsDocument).SelectMany(n => LeafCondition.EnginesIn(n.Name)).Distinct().Order().ToList();
    }

    public LibraryModel Model { get; }

    public int? Edition { get; }

    public WdsNode Root { get; }

    /// <summary>The engine families of this car, or those that the documents of the tree distinguish.</summary>
    public IReadOnlyList<string> Engines { get; }

    /// <summary>Whether a document or folder is meant for the car.</summary>
    public bool Applies(WdsNode node, VehicleFilter filter) => node.Fit == 0 ? library.Applies(Model.TreeCode, node.Name, 0, filter)
        : applies.GetOrAdd((node.Fit, node.Name, filter), key => library.Applies(Model.TreeCode, key.Name, key.Fit, key.Filter));

    readonly System.Collections.Concurrent.ConcurrentDictionary<(int Fit, string Name, VehicleFilter Filter), bool> applies = [];

    /// <summary>What the car must have for a document or folder; null: nothing.</summary>
    public Need? NeedOf(WdsNode node, VehicleFilter filter) => library.NeedOf(node.Fit, filter.Chassis.Count > 0 ? filter : filter with { Chassis = Model.Chassis });

    /// <summary>Whether the car has what a document needs; null when that is not known.</summary>
    public static bool? IsMet(Need need, VehicleFilter filter) =>
        need.Evaluate(n => n.Kind == NeedKind.Option && filter.Equipment != null ? filter.Equipment.Contains(n.Code) : null);

    /// <summary>The document is for a car with other equipment than the user has told.</summary>
    public bool IsForOther(WdsNode node, VehicleFilter filter) => filter.Equipment != null && NeedOf(node, filter) is { } need && IsMet(need, filter) == false;

    /// <summary>The options that make a difference in the documents of this car.</summary>
    public IReadOnlyList<string> Options => options ??= library.OptionsIn(all.Select(n => n.Fit), Model.Chassis);

    IReadOnlyList<string>? options;

    void Index(WdsNode folder)
    {
        foreach (var node in folder.Children)
        {
            parents[node] = folder;
            all.Add(node);
            if (node.IsDocument)
            {
                documents.TryAdd(node.DocKey!, node);
                continue;
            }
            if (node.Code != null)
            {
                if (!components.TryGetValue(node.Code, out var list))
                    components[node.Code] = list = [];
                list.Add(node);
            }
            Index(node);
        }
    }

    /// <summary>The folders of a component; a connector of a module ("A51*1B") that is not listed itself leads to the module.</summary>
    public IReadOnlyList<WdsNode> FindComponent(string code)
    {
        if (components.TryGetValue(code, out var exact))
            return exact;
        int star = code.IndexOf('*');
        return star > 0 && components.TryGetValue(code[..star], out var module) ? module : [];
    }

    public bool IsComponent(string code) => FindComponent(code).Count > 0;

    /// <summary>The first place of a document in the tree; null when this car does not have it.</summary>
    public WdsNode? FindDocument(string docKey) => documents.GetValueOrDefault(docKey);

    public WdsNode? ParentOf(WdsNode node) => parents.GetValueOrDefault(node);

    /// <summary>The folders above a node, without the root.</summary>
    public IReadOnlyList<WdsNode> PathTo(WdsNode node)
    {
        var path = new List<WdsNode>();
        for (var up = ParentOf(node); up != null && up != Root; up = ParentOf(up))
            path.Insert(0, up);
        return path;
    }

    /// <summary>The documents of a component: its own ones and those of all its variants, each once.</summary>
    public IReadOnlyList<WdsNode> DocumentsOf(string code, VehicleFilter filter) =>
        FindComponent(code).SelectMany(f => f.Descendants()).Where(n => n.IsDocument && Applies(n, filter))
            .DistinctBy(n => n.DocKey).ToList();

    /// <summary>The wiring diagrams of this car that show a component.</summary>
    public IReadOnlyList<WdsNode> DiagramsWith(string code, VehicleFilter filter) =>
        library.DiagramsWith(code).Select(FindDocument).OfType<WdsNode>().Where(n => Applies(n, filter))
            .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Components first (an exact code on top), then documents by name, then documents that only have the words in their
    /// text. Every document is listed once.
    /// </summary>
    public IReadOnlyList<CarHit> Search(string query, VehicleFilter filter, int limit = 400)
    {
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return [];
        var hits = new List<CarHit>();
        hits.AddRange(all.Where(n => !n.IsDocument && n.Code != null && Matches(n.Name, words) || n.Code != null && Matches(n.Code, words))
            .DistinctBy(n => (n.Code, n.Name)).OrderBy(n => Rank(n, words[0])).ThenBy(n => n.Name.Length).Select(n => new CarHit(n, HitKind.Component)));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        hits.AddRange(all.Where(n => n.IsDocument && Matches(n.Name, words) && Applies(n, filter) && seen.Add(n.DocKey!))
            .OrderBy(n => Rank(n, words[0])).ThenBy(n => n.Kind != DocKind.Diagram).Select(n => new CarHit(n, HitKind.Name)));
        if (hits.Count < limit)
        {
            hits.AddRange(library.SearchText(query).Select(FindDocument).OfType<WdsNode>()
                .Where(n => Applies(n, filter) && seen.Add(n.DocKey!)).Select(n => new CarHit(n, HitKind.Text)));
        }
        return hits.Count > limit ? hits.GetRange(0, limit) : hits;
    }

    static bool Matches(string text, string[] words) => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    static int Rank(WdsNode node, string word)
    {
        if (word.Equals(node.Code, StringComparison.OrdinalIgnoreCase))
            return 0;
        int at = node.Name.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        return at == 0 ? 1 : at > 0 && !char.IsLetterOrDigit(node.Name[at - 1]) ? 2 : 3;
    }
}
