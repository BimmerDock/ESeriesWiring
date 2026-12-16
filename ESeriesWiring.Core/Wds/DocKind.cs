namespace ESeriesWiring.Core.Wds;

/// <summary>The document types of WDS; the values are the icon numbers of its navigation tree.</summary>
public enum DocKind
{
    Other = 0,
    Diagram = 11,
    Location = 13,
    Connector = 15,
    Pinout = 17,
    Values = 19,
    Help = 21,
    Check = 23,
    Description = 25,
    Measuring = 27,
}

public static class DocKinds
{
    /// <summary>The order in which the types are listed: what one needs first at the car comes first.</summary>
    public static IReadOnlyList<DocKind> Order { get; } =
    [
        DocKind.Diagram, DocKind.Pinout, DocKind.Connector, DocKind.Location, DocKind.Description, DocKind.Check,
        DocKind.Values, DocKind.Help, DocKind.Measuring, DocKind.Other,
    ];

    /// <summary>From the "image" number of a tree leaf.</summary>
    public static DocKind FromIcon(string? icon) =>
        int.TryParse(icon, out int n) && Enum.IsDefined((DocKind)n) ? (DocKind)n : DocKind.Other;

    /// <summary>From the "DiagnosisDocument" meta of a page, for documents no tree refers to.</summary>
    public static DocKind FromMeta(string? meta) => meta switch
    {
        "InstallationLocation" => DocKind.Location,
        "PlugImage" => DocKind.Connector,
        "Pinassignments" => DocKind.Pinout,
        "FunctionalDescription" => DocKind.Description,
        "HelpInformation" => DocKind.Help,
        "FunctiontestInstructions" => DocKind.Check,
        "DesiredValues" => DocKind.Values,
        "MeasuringEquipment" => DocKind.Measuring,
        _ => DocKind.Other,
    };
}
