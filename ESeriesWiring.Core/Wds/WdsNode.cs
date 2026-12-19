namespace ESeriesWiring.Core.Wds;

/// <summary>A folder or a document of the WDS navigation tree.</summary>
public sealed class WdsNode
{
    public required string Name { get; init; }

    /// <summary>The component code of a component folder (e.g. X114), as the diagrams refer to it.</summary>
    public string? Code { get; init; }

    /// <summary>Documents only: the file name without extension (e.g. SP0000014320), the same in every language and edition.</summary>
    public string? DocKey { get; init; }

    public DocKind Kind { get; init; }

    /// <summary>The edition the node comes from when trees of several editions are merged (0: not known).</summary>
    public int Edition { get; set; }

    /// <summary>The cars it is meant for, as a number of the fits in the library (0: not known, or all of them).</summary>
    public int Fit { get; set; }

    public List<WdsNode> Children { get; } = [];

    public bool IsDocument => DocKey != null;

    public override string ToString() => Name;

    public IEnumerable<WdsNode> Descendants()
    {
        foreach (var child in Children)
        {
            yield return child;
            foreach (var below in child.Descendants())
                yield return below;
        }
    }
}
