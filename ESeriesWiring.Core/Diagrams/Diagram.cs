namespace ESeriesWiring.Core.Diagrams;

/// <summary>A wiring diagram as plain shapes and texts, independent of how it is drawn.</summary>
public sealed class Diagram
{
    public string Title { get; init; } = "";

    /// <summary>The visible area in the units of the diagram.</summary>
    public double X { get; init; }

    public double Y { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    /// <summary>
    /// An overview of the control units and the buses between them. Its lines are no wires, and its labels no colours:
    /// "GR" is the cruise control, not grey.
    /// </summary>
    public bool IsBusDiagram { get; init; }

    public List<DiagramShape> Shapes { get; } = [];

    public List<DiagramText> Texts { get; } = [];

    /// <summary>The components and connectors of the diagram that can be clicked (e.g. A65, X1171).</summary>
    public IEnumerable<string> Codes => Texts.SelectMany(t => t.Runs).Select(r => r.Code).OfType<string>().Distinct();
}

/// <summary>An outline in SVG path syntax. Colours are #RRGGBB; null means no fill or no line.</summary>
public sealed record DiagramShape(string Path, string? Fill, string? Stroke, double StrokeWidth, bool Round, double[]? Dash, double Opacity, double[]? Matrix);

/// <summary>One line of text with its baseline at (X, Y).</summary>
public sealed record DiagramText(double X, double Y, double Size, IReadOnlyList<DiagramRun> Runs)
{
    public string Text => string.Concat(Runs.Select(r => r.Text));
}

/// <summary>A piece of a text line; <paramref name="Code"/> is the component it leads to.</summary>
public sealed record DiagramRun(string Text, string? Code);
