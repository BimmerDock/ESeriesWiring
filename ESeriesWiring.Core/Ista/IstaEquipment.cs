using ESeriesWiring.Core.Vehicles;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>The options, control units and other equipment that the rules of ISTA ask for, and which types could have which options.</summary>
sealed class IstaEquipment
{
    readonly Dictionary<(NeedKind Kind, long Id), string> codes = [];
    readonly Dictionary<(NeedKind Kind, string Code), string> names = [];

    IstaEquipment()
    {
    }

    public IReadOnlyDictionary<(NeedKind, long), string> Codes => codes;

    public IReadOnlyDictionary<(NeedKind, string), string> Names => names;

    public static IstaEquipment Read(SqliteConnection index, IEnumerable<IstaRule> rules)
    {
        var asked = rules.SelectMany(r => r.Flatten()).OfType<IstaRule.Fitted>().Select(f => (f.Kind, f.Id)).ToHashSet();
        var result = new IstaEquipment();
        Add(NeedKind.Option, "XEP_SALAPAS", "NAME");
        Add(NeedKind.ControlUnit, "XEP_ECUCLIQUES", "CLIQUENKURZBEZEICHNUNG");
        Add(NeedKind.Other, "XEP_EQUIPMENT", "NAME");
        return result;

        void Add(NeedKind kind, string table, string column)
        {
            if (!HasTable(index, table))
                return;
            foreach (var row in index.Rows($"SELECT ID, COALESCE({column}, ''), COALESCE(TITLE_ENGB, '') FROM {table}"))
            {
                if (!asked.Contains((kind, row.Long(0))) || Need.Clean(row.Text(1)) is not { Length: > 0 } code)
                    continue;
                result.codes[(kind, row.Long(0))] = code;
                if (string.IsNullOrEmpty(result.names.GetValueOrDefault((kind, code))))
                    result.names[(kind, code)] = row.Text(2).Trim();
            }
        }
    }

    static bool HasTable(SqliteConnection index, string name) => index.Rows($"SELECT name FROM sqlite_master WHERE name = '{name}'").Any();

    /// <summary>For the types ISTA has a list of; those before 2004 have none. Of the options only those the rules ask for.</summary>
    public IReadOnlyDictionary<string, TypeOptions> ReadTypes(IstaSource source, CancellationToken cancel)
    {
        using var index = source.Open(IstaSource.Index);
        var result = new Dictionary<string, TypeOptions>();
        if (!HasTable(index, "STD_TYPEKEY_SA_LINK"))
            return result;
        var types = new Dictionary<long, string>();
        foreach (var row in index.Rows($"""
            SELECT t.ID, t.NAME, c.NAME FROM XEP_VEHICLES v JOIN XEP_CHARACTERISTICS t ON t.ID = v.TYPEKEYID JOIN XEP_CHARACTERISTICS c ON c.ID = v.CHARACTERISTICID
            WHERE c.PARENTID = {IstaCars.ChassisProperty}
            """))
        {
            if (row.Text(2) is ['E', >= '0' and <= '9', >= '0' and <= '9'])
                types[row.Long(0)] = row.Text(1);
        }
        int count = 0;
        // "2008-09-01 00:00:00"
        foreach (var row in index.Rows("SELECT VEHICLETYPE_ID, SALAPA_OID, VBA_SOP FROM STD_TYPEKEY_SA_LINK"))
        {
            if (++count % 100_000 == 0)
                cancel.ThrowIfCancellationRequested();
            if (!types.TryGetValue(row.Long(0), out string? type) || row.Text(2) is not { Length: >= 7 } start
                || !int.TryParse(start.AsSpan(0, 4), out int year) || !int.TryParse(start.AsSpan(5, 2), out int month))
                continue;
            int from = year * 100 + month;
            if (!result.TryGetValue(type, out var list))
                list = new TypeOptions(from, new HashSet<string>());
            if (codes.TryGetValue((NeedKind.Option, row.Long(1)), out string? code))
                ((HashSet<string>)list.Codes).Add(code);
            result[type] = from < list.From ? list with { From = from } : list;
        }
        return result;
    }
}
