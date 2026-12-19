using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Vehicles;

public enum Steering
{
    Unknown,
    Left,
    Right,
}

/// <summary>What is known about the car; everything that is left out does not limit the list.</summary>
public sealed record VehicleFilter
{
    /// <summary>The chassis of the chosen model: several models share a tree (E87 and E90, E83 and E85).</summary>
    public IReadOnlyList<string> Chassis { get; init; } = [];

    /// <summary>Engine family: M54, N52…</summary>
    public string? Engine { get; init; }

    /// <summary>Any day of the month of production.</summary>
    public DateOnly? BuildMonth { get; init; }

    public Steering Steering { get; init; }

    /// <summary>BMW's code of the type (PG21), from the chassis number: it tells what the car could be ordered with.</summary>
    public string? Type { get; init; }

    /// <summary>The codes of the optional equipment the car has; null when the user has not told. It hides nothing.</summary>
    public IReadOnlySet<string>? Equipment { get; init; }

    /// <summary>Show what needs equipment that the type was never sold with too.</summary>
    public bool ShowUnavailable { get; init; }

    public bool IsEmpty => Chassis.Count == 0 && Engine == null && BuildMonth == null && Steering == Steering.Unknown && Type == null;
}

/// <summary>The BMW engine families of the cars in WDS.</summary>
public static partial class Engines
{
    static readonly HashSet<string> Diesel = ["M21", "M41", "M47", "M51", "M57", "M67", "N47", "N57"];

    static readonly HashSet<string> Petrol =
    [
        "M30", "M40", "M42", "M43", "M44", "M50", "M52", "M54", "M56", "M60", "M62", "M70", "M73",
        "N12", "N13", "N20", "N26", "N40", "N42", "N43", "N45", "N46", "N51", "N52", "N53", "N54", "N55", "N62", "N63", "N73", "N74",
        "S38", "S50", "S52", "S54", "S55", "S62", "S63", "S65", "S70", "S85",
    ];

    public static bool IsDiesel(string family) => Diesel.Contains(family);

    /// <summary>"M57/TU2TOP engine" → "M57"; null when the text does not start with a known engine ("S10" is a phone).</summary>
    public static string? FamilyOf(string text)
    {
        var match = Family().Match(text);
        return match.Success && (Diesel.Contains(match.Value) || Petrol.Contains(match.Value)) ? match.Value : null;
    }

    [GeneratedRegex(@"^[MNS]\d\d(?=\D|$)")]
    private static partial Regex Family();
}
