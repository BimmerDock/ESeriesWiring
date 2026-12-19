using System.Globalization;
using System.Text;

namespace ESeriesWiring.Core.Vehicles;

/// <summary>One kind of car a document is meant for. Months count from year 0; both ends belong to it.</summary>
/// <param name="Engine">The engine family (N52), or "" when ISTA does not name one.</param>
/// <param name="Need">What such a car must have besides; null: nothing.</param>
public sealed record FitEntry(string Chassis, string Engine, Steering Steering, int From, int To, Need? Need = null)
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

    /// <param name="never">Options a car of the type never had.</param>
    public bool Applies(VehicleFilter filter, IReadOnlySet<string>? never = null) =>
        Matching(filter).Any(e => e.Need == null || never == null
            || e.Need.Evaluate(n => n.Kind == NeedKind.Option && never.Contains(n.Code) ? false : null) != false);

    /// <summary>What the car must have for the document; null: nothing.</summary>
    public Need? NeedOf(VehicleFilter filter)
    {
        var needs = Matching(filter).Select(e => e.Need).Distinct().ToList();
        if (needs.Count == 0 || needs.Contains(null))
            return null;
        var all = Need.AnyOf(needs!);
        return all == Need.None ? null : all;
    }

    IEnumerable<FitEntry> Matching(VehicleFilter filter)
    {
        int? month = filter.BuildMonth is { } built ? FitEntry.Months(built) : null;
        foreach (var e in Entries)
        {
            if ((filter.Chassis.Count == 0 || filter.Chassis.Contains(e.Chassis))
                && (filter.Engine == null || e.Engine.Length == 0 || e.Engine == filter.Engine)
                && (filter.Steering == Steering.Unknown || e.Steering == Steering.Unknown || e.Steering == filter.Steering)
                && (month == null || month >= e.From && month <= e.To))
                yield return e;
        }
    }

    /// <summary>
    /// One line per engine, steering and period: "N52 1 24087 24150 E90 E91", and " ?S522" when the car must have
    /// something; " ?0" for the same as the first of these.
    /// </summary>
    public string Write()
    {
        var text = new StringBuilder();
        var needs = new List<string>();
        foreach (var group in Entries.GroupBy(e => (e.Engine, e.Steering, e.From, e.To, Need: e.Need?.ToString())))
        {
            text.Append(CultureInfo.InvariantCulture, $"{(group.Key.Engine.Length == 0 ? "-" : group.Key.Engine)} {(int)group.Key.Steering} {group.Key.From} {group.Key.To} ")
                .AppendJoin(' ', group.Select(e => e.Chassis));
            if (group.Key.Need is { } need)
            {
                int known = needs.IndexOf(need);
                if (known < 0)
                    needs.Add(need);
                text.Append(" ?").Append(known < 0 ? need : known.ToString(CultureInfo.InvariantCulture));
            }
            text.Append('\n');
        }
        return text.ToString();
    }

    public static CarFit Read(string text)
    {
        var entries = new List<FitEntry>();
        var needs = new List<Need>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ');
            int[] numbers = parts[1..4].Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            Need? need = null;
            if (parts[^1][0] == '?')
            {
                if (int.TryParse(parts[^1].AsSpan(1), CultureInfo.InvariantCulture, out int known))
                    need = needs[known];
                else
                    needs.Add(need = Need.Parse(parts[^1][1..]));
                parts = parts[..^1];
            }
            entries.AddRange(parts[4..].Select(chassis => new FitEntry(string.Intern(chassis), parts[0] == "-" ? "" : string.Intern(parts[0]), (Steering)numbers[0], numbers[1], numbers[2], need)));
        }
        return new CarFit(entries);
    }
}
