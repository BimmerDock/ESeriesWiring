using ESeriesWiring.Core.Vehicles;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>The chassis numbers of the E-series cars: which car has the last seven characters.</summary>
static class IstaVins
{
    const long SalesNameProperty = 63826443;

    /// <param name="Code">The type (PG21).</param>
    /// <param name="Vin">The characters 4 to 7 of the complete chassis number; empty when ISTA does not say.</param>
    /// <param name="Gearbox">"M", "A" or empty.</param>
    public sealed record CarType(string Code, string Vin, string Gearbox, string Chassis, string Engine, Steering Steering, string Name);

    /// <param name="Month">yyyyMM</param>
    public readonly record struct Range(string First, string Last, CarType Type, int Month);

    /// <summary>
    /// Sorted; no two overlap. Of the E30 to E36 too, which the app has no diagrams of, so that it can say so. Not of
    /// later cars: those can end with the same seven characters, and are many times as many.
    /// </summary>
    public static IReadOnlyList<Range> Read(IstaSource source, CancellationToken cancel)
    {
        using var index = source.Open(IstaSource.Index);
        var cars = new Dictionary<string, CarType>();
        foreach (var row in index.Rows($"""
            SELECT t.NAME, MAX(CASE c.PARENTID WHEN {IstaCars.ChassisProperty} THEN c.NAME END), MAX(CASE c.PARENTID WHEN {IstaCars.EngineProperty} THEN c.NAME END),
                MAX(CASE c.PARENTID WHEN {IstaCars.SteeringProperty} THEN c.NAME END), MAX(CASE c.PARENTID WHEN {SalesNameProperty} THEN COALESCE(c.TITLE_ENGB, c.NAME) END)
            FROM XEP_VEHICLES v JOIN XEP_CHARACTERISTICS t ON t.ID = v.TYPEKEYID JOIN XEP_CHARACTERISTICS c ON c.ID = v.CHARACTERISTICID
            WHERE c.PARENTID IN ({IstaCars.ChassisProperty}, {IstaCars.EngineProperty}, {IstaCars.SteeringProperty}, {SalesNameProperty}) GROUP BY t.ID
            """))
        {
            string chassis = row.Text(1), name = row.Text(4);
            if (chassis is ['E', >= '0' and <= '9', >= '0' and <= '9'])
                cars.TryAdd(row.Text(0), new CarType(row.Text(0), "", "", chassis, Engines.FamilyOf(row.Text(2)) ?? "", IstaCars.SteeringOf(row.Text(3)), name == "-" ? "" : name));
        }
        cancel.ThrowIfCancellationRequested();

        var types = new Dictionary<CarType, CarType>();
        var result = new List<Range>();
        // Then those that were put together in other countries: most are in the first table too
        Add("VINRANGES", "PRODUCTIONDATEYEAR", "PRODUCTIONDATEMONTH");
        var known = result.Select(r => r.First).ToHashSet(StringComparer.Ordinal);
        int regular = result.Count;
        Add("VINRANGES_CKDALL", "PACKAGINGDATEYEAR", "PACKAGINGDATEMONTH");
        var all = result.Take(regular).Concat(result.Skip(regular).Where(r => !known.Contains(r.First))).OrderBy(r => r.First, StringComparer.Ordinal).ToList();

        var ranges = new List<Range>(all.Count);
        foreach (var range in all)
        {
            if (ranges.Count == 0 || string.CompareOrdinal(range.First, ranges[^1].Last) > 0)
                ranges.Add(range);
        }
        return ranges;

        void Add(string table, string year, string month)
        {
            var columns = index.Rows($"SELECT name FROM pragma_table_info('{table}')").Select(r => r.Text(0)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!new[] { "VINBANDFROM", "VINBANDTO", "TYPSCHLUESSEL", year, month }.All(columns.Contains))
                return;
            string vin = columns.Contains("VIN17_4_7") ? "VIN17_4_7" : "NULL", gearbox = columns.Contains("GEARBOX_TYPE") ? "GEARBOX_TYPE" : "NULL";
            int count = 0;
            foreach (var row in index.Rows($"SELECT TYPSCHLUESSEL, VINBANDFROM, VINBANDTO, CAST({year} AS INT) * 100 + CAST({month} AS INT), {vin}, {gearbox} FROM {table}"))
            {
                if (++count % 100_000 == 0)
                    cancel.ThrowIfCancellationRequested();
                if (!cars.TryGetValue(row.Text(0), out var car) || row.Text(1) is not { Length: Vehicles.Vin.ShortLength } first
                    || row.Text(2) is not { Length: Vehicles.Vin.ShortLength } last || row.LongOrNull(3) is not { } built || built % 100 is < 1 or > 12)
                    continue;
                car = car with { Vin = row.Text(4), Gearbox = row.Text(5) };
                if (types.TryGetValue(car, out var same))
                    car = same;
                else
                    types[car] = car;
                result.Add(new Range(first, last, car, (int)built));
            }
        }
    }
}
