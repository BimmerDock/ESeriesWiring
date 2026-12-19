using ESeriesWiring.Core.Vehicles;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>The cars of ISTA, reduced to the kinds its rules can tell apart.</summary>
sealed class IstaCars
{
    // The properties of a car, as the rules refer to them
    internal const long ChassisProperty = 53088651, EngineProperty = 53363595, SteeringProperty = 53508235;

    sealed record Kind(string Chassis, string Engine, Steering Steering, int From, int To, IReadOnlyDictionary<long, long[]> Properties);

    readonly IReadOnlyList<Kind> kinds;

    IstaCars(IReadOnlyList<Kind> kinds) => this.kinds = kinds;

    /// <param name="chassis">The chassis the app is about (E90…).</param>
    /// <param name="rules">All rules that will be asked: cars they cannot tell apart become one kind.</param>
    public static IstaCars Read(SqliteConnection index, IReadOnlySet<string> chassis, IEnumerable<IstaRule> rules, CancellationToken cancel)
    {
        var asked = rules.SelectMany(r => r.Flatten()).OfType<IstaRule.Has>().Select(h => (h.Property, h.Value)).ToHashSet();
        var properties = asked.Select(a => a.Property).ToHashSet();

        var values = new Dictionary<long, (long Property, string Name)>();
        foreach (var row in index.Rows("SELECT ID, PARENTID, COALESCE(NAME, TITLE_ENGB, '') FROM XEP_CHARACTERISTICS WHERE PARENTID IS NOT NULL"))
            values[row.Long(0)] = (row.Long(1), row.Text(2));
        cancel.ThrowIfCancellationRequested();

        var cars = new Dictionary<long, List<long>>();
        foreach (var row in index.Rows("SELECT TYPEKEYID, CHARACTERISTICID FROM XEP_VEHICLES"))
        {
            if (!cars.TryGetValue(row.Long(0), out var list))
                cars[row.Long(0)] = list = [];
            list.Add(row.Long(1));
        }

        // The months in which the cars of a type were built
        var built = new Dictionary<string, (int From, int To)>();
        foreach (var row in index.Rows("""
            SELECT TYPSCHLUESSEL, MIN(CAST(PRODUCTIONDATEYEAR AS INT) * 100 + CAST(PRODUCTIONDATEMONTH AS INT)), MAX(CAST(PRODUCTIONDATEYEAR AS INT) * 100 + CAST(PRODUCTIONDATEMONTH AS INT))
            FROM VINRANGES WHERE CAST(PRODUCTIONDATEYEAR AS INT) > 1980 GROUP BY 1
            """))
            built[row.Text(0)] = ((int)row.Long(1), (int)row.Long(2));
        cancel.ThrowIfCancellationRequested();

        var kinds = new Dictionary<string, Kind>();
        foreach (var (type, list) in cars)
        {
            var own = list.Append(type).Distinct().Where(values.ContainsKey).Select(v => (Value: v, values[v].Property, values[v].Name)).ToList();
            string body = NameOf(ChassisProperty);
            if (!chassis.Contains(body))
                continue;
            string engine = Engines.FamilyOf(NameOf(EngineProperty)) ?? "";
            var steering = NameOf(SteeringProperty) switch { "LL" => Steering.Left, "RL" => Steering.Right, _ => Steering.Unknown };
            var months = values.TryGetValue(type, out var key) && built.TryGetValue(key.Name, out var range) ? range : (From: 0, To: 0);
            // Of a value no rule asks for it only matters that it is another one (0)
            var known = own.Where(v => properties.Contains(v.Property)).GroupBy(v => v.Property)
                .ToDictionary(g => g.Key, g => g.Select(v => asked.Contains((g.Key, v.Value)) ? v.Value : 0).Distinct().Order().ToArray());
            string signature = $"{body} {engine} {steering} {months} " + string.Join(' ', known.OrderBy(k => k.Key).Select(k => $"{k.Key}={string.Join(',', k.Value)}"));
            kinds.TryAdd(signature, new Kind(body, engine, steering, months.From, months.To, known));

            string NameOf(long property) => own.FirstOrDefault(v => v.Property == property).Name ?? "";
        }
        return new IstaCars(kinds.Values.ToList());
    }

    public int Count => kinds.Count;

    /// <summary>The chassis with the months they were built in (yyyyMM; 0 when ISTA does not say).</summary>
    public IReadOnlyDictionary<string, (int From, int To)> Chassis => kinds.GroupBy(k => k.Chassis)
        .ToDictionary(g => g.Key, g => (g.Where(k => k.From > 0).Select(k => k.From).DefaultIfEmpty().Min(), g.Max(k => k.To)));

    /// <summary>The months in which each kind of car was built, as <see cref="Fit"/> counts them.</summary>
    public IReadOnlyDictionary<(string Chassis, string Engine, Steering Steering), (int From, int To)> Production =>
        kinds.GroupBy(k => (k.Chassis, k.Engine, k.Steering)).ToDictionary(g => g.Key, g => (g.Min(First), g.Max(Last)));

    static int First(Kind kind) => kind.To > 0 ? FitEntry.Months(kind.From) - 1 : 0;

    static int Last(Kind kind) => kind.To > 0 ? FitEntry.Months(kind.To) + 1 : CarFit.Always;

    /// <summary>The cars a rule allows. Null: all of them, at any time.</summary>
    public CarFit? Fit(IstaRule rule)
    {
        if (rule is IstaRule.All { Parts.Count: 0 } or IstaRule.Unknown)
            return null;
        int[] changes = rule.Flatten().OfType<IstaRule.Built>().Select(b => b.Month).Distinct().Order().ToArray();
        var ranges = new Dictionary<(string Chassis, string Engine, Steering Steering), List<(int From, int To)>>();
        bool everything = true;
        foreach (var kind in kinds)
        {
            bool known = kind.To > 0;
            int first = known ? kind.From : 190001, last = known ? kind.To : 209912;
            // From one change to the next the answer is the same
            int[] starts = [first, .. changes.Where(c => c > first && c <= last)];
            for (int i = 0; i < starts.Length; i++)
            {
                if (rule.Evaluate(kind.Properties, starts[i]) == false)
                {
                    everything = false;
                    continue;
                }
                // The month of a change can be either side of it, like the first and the last month of a type
                int from = i > 0 ? FitEntry.Months(starts[i]) : First(kind);
                int to = i < starts.Length - 1 ? FitEntry.Months(starts[i + 1]) : Last(kind);
                var key = (kind.Chassis, kind.Engine, kind.Steering);
                if (!ranges.TryGetValue(key, out var list))
                    ranges[key] = list = [];
                list.Add((from, to));
            }
        }
        return everything ? null : new CarFit(ranges.OrderBy(r => r.Key).SelectMany(r => Join(r.Value).Select(p => new FitEntry(r.Key.Chassis, r.Key.Engine, r.Key.Steering, p.From, p.To))).ToList());
    }

    static IEnumerable<(int From, int To)> Join(List<(int From, int To)> periods)
    {
        periods.Sort();
        var open = periods[0];
        foreach (var next in periods.Skip(1))
        {
            if (next.From <= open.To + 1)
            {
                open.To = Math.Max(open.To, next.To);
                continue;
            }
            yield return open;
            open = next;
        }
        yield return open;
    }
}
