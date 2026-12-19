namespace ESeriesWiring.Core.Ista;

/// <summary>
/// The E-series cars that ISTA has wiring diagrams for. Those that WDS has too are divided up as there, so that both
/// meet in one car; the E67, E72 and E84 are only in ISTA. The cars before the E38 have no diagrams in ISTA.
/// </summary>
static class IstaModels
{
    /// <param name="Tree">Cars with the same one share a tree, like in WDS.</param>
    public sealed record Model(string Code, string Tree, string Series, string[] Chassis, string? From = null, string? To = null);

    public static readonly IReadOnlyList<Model> All =
    [
        new("e38old", "e38old", "7", ["E38"], "1994-03", "1998-09"),
        new("e38new", "e38new", "7", ["E38"], "1998-09"),
        new("e39old", "e39old", "5", ["E39"], "1995-12", "1998-09"),
        new("e39new", "e39new", "5", ["E39"], "1998-09"),
        new("e46", "e46", "3", ["E46"]),
        new("e87", "e87", "1", ["E81", "E82", "E87", "E88"]),
        new("e90", "e87", "3", ["E90", "E91", "E92", "E93"]),
        new("e60e61", "e60e61", "5", ["E60", "E61"]),
        new("e63e64", "e60e61", "6", ["E63", "E64"]),
        new("e65e66", "e65e66", "7", ["E65", "E66", "E68"]),
        new("e67", "e67", "7", ["E67"]),
        new("e84", "e84", "X1", ["E84"]),
        new("e83", "e83", "X3", ["E83"]),
        new("e53", "e53", "X5", ["E53"]),
        new("e70", "e70", "X5", ["E70"]),
        new("e71", "e70", "X6", ["E71"]),
        new("e72", "e72", "X6", ["E72"]),
        new("e85", "e83", "Z4", ["E85", "E86"]),
        new("e52", "e52", "Z8", ["E52"]),
        new("e89", "e87", "Z4", ["E89"]),
    ];

    /// <summary>ISTA has no pictures of the cars: the armoured E67 looks like an E66, and the hybrid E72 like an E71.</summary>
    public static string? LooksLike(string code) => code switch
    {
        "e67" => "e65e66",
        "e72" => "e71",
        _ => null,
    };

    /// <summary>
    /// WDS has two trees for the E38 and E39, for the cars before and after 09/1998, and divides the documents better than
    /// the rules of ISTA do: what it only has in one of them does not belong into the other.
    /// </summary>
    public static string? OtherHalf(string tree) => tree switch
    {
        "e38old" => "e38new",
        "e38new" => "e38old",
        "e39old" => "e39new",
        "e39new" => "e39old",
        _ => null,
    };

    public static IReadOnlyList<IstaGroup> Groups => All.GroupBy(m => m.Tree)
        .Select(g => new IstaGroup(g.Key, g.SelectMany(m => m.Chassis).Distinct().ToArray(), Month(g.First().From), Month(g.First().To))).ToList();

    static int? Month(string? text) => text == null ? null : int.Parse(text.Replace("-", ""));
}
