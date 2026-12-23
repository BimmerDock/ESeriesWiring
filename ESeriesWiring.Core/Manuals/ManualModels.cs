using ESeriesWiring.Core.Ista;

namespace ESeriesWiring.Core.Manuals;

/// <summary>
/// The cars of the old manuals. Those before the E38 are neither in WDS nor in ISTA; the others get the manuals as a
/// folder in the tree they already have.
/// </summary>
static class ManualModels
{
    public const string Compact = "E36/5", Z3 = "E36/7";

    static readonly IReadOnlyList<IstaModels.Model> Old =
    [
        new("e36", "e36", "3", ["E36"]),
        new("e36_5", "e36_5", "3", [Compact]),
        new("e30", "e30", "3", ["E30"]),
        new("e34", "e34", "5", ["E34"]),
        new("e28", "e28", "5", ["E28"]),
        new("e24", "e24", "6", ["E24"]),
        new("e32", "e32", "7", ["E32"]),
        new("e23", "e23", "7", ["E23"]),
        new("e31", "e31", "8", ["E31"]),
        new("e36_7", "e36_7", "Z3", [Z3]),
    ];

    public static IReadOnlyList<IstaModels.Model> All { get; } = [.. Old, .. IstaModels.All.Where(m => m.Code is "e38old" or "e38new" or "e39old" or "e39new" or "e46")];

    /// <summary>The E36 is a sedan, coupe or convertible, a Compact or a Z3 in ISTA: only the name of the car tells.</summary>
    public static string? BodyOf(string chassis, string name) => chassis != "E36" ? null
        : name.StartsWith("Z3", StringComparison.OrdinalIgnoreCase) ? Z3
        : name.EndsWith("ti", StringComparison.OrdinalIgnoreCase) || name.Contains("compact", StringComparison.OrdinalIgnoreCase) ? Compact : null;
}
