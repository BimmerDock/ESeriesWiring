using System.Globalization;
using System.Text;

namespace ESeriesWiring.Core.Vehicles;

/// <summary>One kind of car a document is meant for. Months count from year 0; both ends belong to it.</summary>
/// <param name="Engine">The engine family (N52), or "" when ISTA does not name one.</param>
public sealed record FitEntry(string Chassis, string Engine, Steering Steering, int From, int To)
{
    /// <summary>202603 → months since year 0</summary>
    public static int Months(int yearMonth) => yearMonth / 100 * 12 + yearMonth % 100;

    public static int Months(DateOnly day) => day.Year * 12 + day.Month;
}

/// <summary>
/// The cars a document is meant for, worked out from the rules of ISTA when it is read in. Unlike the conditions in the
/// names of WDS (see <see cref="LeafCondition"/>) it is exact about chassis, engine, steering and month of production.
/// </summary>
public sealed class CarFit(IReadOnlyList<FitEntry> entries)
{
    /// <summary>The end of a period that is still open.</summary>
    public const int Always = 99999;

    public IReadOnlyList<FitEntry> Entries { get; } = entries;

    public bool Applies(VehicleFilter filter)
    {
        int? month = filter.BuildMonth is { } built ? FitEntry.Months(built) : null;
        foreach (var e in Entries)
        {
            if ((filter.Chassis.Count == 0 || filter.Chassis.Contains(e.Chassis))
                && (filter.Engine == null || e.Engine.Length == 0 || e.Engine == filter.Engine)
                && (filter.Steering == Steering.Unknown || e.Steering == Steering.Unknown || e.Steering == filter.Steering)
                && (month == null || month >= e.From && month <= e.To))
                return true;
        }
        return false;
    }

    /// <summary>One line per engine, steering and period: "N52 1 24087 24150 E90 E91".</summary>
    public string Write()
    {
        var text = new StringBuilder();
        foreach (var group in Entries.GroupBy(e => (e.Engine, e.Steering, e.From, e.To)))
        {
            text.Append(CultureInfo.InvariantCulture, $"{(group.Key.Engine.Length == 0 ? "-" : group.Key.Engine)} {(int)group.Key.Steering} {group.Key.From} {group.Key.To} ")
                .AppendJoin(' ', group.Select(e => e.Chassis)).Append('\n');
        }
        return text.ToString();
    }

    public static CarFit Read(string text)
    {
        var entries = new List<FitEntry>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ');
            int[] numbers = parts[1..4].Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            entries.AddRange(parts[4..].Select(chassis => new FitEntry(chassis, parts[0] == "-" ? "" : parts[0], (Steering)numbers[0], numbers[1], numbers[2])));
        }
        return new CarFit(entries);
    }
}
