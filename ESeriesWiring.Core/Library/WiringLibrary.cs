using System.Globalization;
using System.Text.RegularExpressions;
using BimmerDock.Ista;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Ista;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Library;

/// <summary>An edition in the library: WDS 12 ("12.0", 09/2007) and 15 ("15.0", 03/2009), ISTA ("4.59.40", 05/2026), or the old PDF manuals ("1982–2000").</summary>
public sealed record LibraryEdition(int Id, string Version, string Disc, string Date, string Language)
{
    /// <summary>The number of ISTA among the editions: it is newer than every WDS.</summary>
    public const int Ista = 100;

    /// <summary>The number of the PDF manuals: they are older than every WDS. Which year they are for says their tree.</summary>
    public const int Manuals = 1;

    public bool IsIsta => Id == Ista;

    public bool IsManuals => Id == Manuals;
}

/// <summary>A car of the library, with the editions that know it (newest first).</summary>
public sealed record LibraryModel(string Code, string TreeCode, string Series, IReadOnlyList<string> Chassis, string? From, string? To, byte[]? Picture, IReadOnlyList<int> Editions);

/// <summary>What an edition has for a document; equal <paramref name="ContentId"/>s mean equal content.</summary>
public sealed record DocVersion(int Edition, long ContentId, DocKind Kind, string Title);

/// <summary>A hit of the search across all cars: a component (with <paramref name="Code"/>) or a document.</summary>
public sealed record LibraryEntry(string TreeCode, string? Code, string? DocKey, DocKind Kind, string Name, int Fit = 0);

/// <summary>The file is not a library, or one of another version of the app.</summary>
public sealed class LibraryFormatException(bool isNewer) : Exception("Not a library of this version")
{
    public bool IsNewer { get; } = isNewer;
}

/// <summary>Read access to a library file. Safe to use from several threads.</summary>
public sealed partial class WiringLibrary
{
    readonly Dictionary<(string, int), WdsNode> trees = [];
    readonly Lazy<Dictionary<int, CarFit>> fits;

    WiringLibrary(string path)
    {
        FilePath = path;
        using var connection = LibraryFormat.Open(path, SqliteOpenMode.ReadOnly);
        if (Query(connection, "PRAGMA application_id", r => r.GetInt32(0)).FirstOrDefault() != LibraryFormat.ApplicationId)
            throw new LibraryFormatException(isNewer: false);
        int version = Query(connection, "PRAGMA user_version", r => r.GetInt32(0)).First();
        if (version is < LibraryFormat.OldestVersion or > LibraryFormat.Version)
            throw new LibraryFormatException(isNewer: version > LibraryFormat.Version);

        Editions = Query(connection, "SELECT id, version, disc, date, language FROM edition ORDER BY id DESC",
            r => new LibraryEdition(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        HasFits = version >= 2;
        HasVins = Query(connection, "SELECT count(*) FROM sqlite_master WHERE name = 'vin'", r => r.GetInt32(0)).First() > 0;
        fits = new(ReadFits, LazyThreadSafetyMode.ExecutionAndPublication);
        bool hasEquipment = Query(connection, "SELECT count(*) FROM sqlite_master WHERE name = 'equipment'", r => r.GetInt32(0)).First() > 0;
        equipment = !hasEquipment ? [] : Query(connection, "SELECT kind, code, name FROM equipment", r => (Key: ((NeedKind)r.GetInt32(0), r.GetString(1)), Name: r.GetString(2)))
            .ToDictionary(e => e.Key, e => e.Name);
        typeOptions = !hasEquipment ? [] : Query(connection, "SELECT type, month, codes FROM type_option",
                r => (Type: r.GetString(0), Options: new TypeOptions(r.GetInt32(1), r.GetString(2).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet())))
            .ToDictionary(t => t.Type, t => t.Options);
        listed = typeOptions.Values.SelectMany(t => t.Codes).ToHashSet();
        // The newest edition describes a car; the order is that of its start page, cars only an older one has come last.
        // ISTA has neither pictures nor an order: it only counts for the cars that WDS does not know
        var models = Query(connection, $"SELECT code, edition, tree, series, chassis, first_month, last_month, picture FROM model ORDER BY edition IN ({LibraryEdition.Ista}, {LibraryEdition.Manuals}), edition DESC, position",
                r => new LibraryModel(r.GetString(0), r.GetString(2), r.GetString(3), r.GetString(4).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    Text(r, 5), Text(r, 6), r.IsDBNull(7) ? null : (byte[])r[7], [r.GetInt32(1)]))
            .GroupBy(m => m.Code).Select(g => g.First() with { Editions = g.SelectMany(m => m.Editions).OrderDescending().ToArray() }).ToList();
        Models = models.Select(m => m.Picture != null || IstaModels.LooksLike(m.Code) is not { } similar ? m
            : m with { Picture = models.Find(o => o.Code == similar)?.Picture }).ToList();
    }

    /// <exception cref="LibraryFormatException"/>
    /// <exception cref="SqliteException"/>
    public static WiringLibrary Open(string path) => new(path);

    /// <summary>Lets go of the file, so that it can be replaced or its drive removed.</summary>
    public static void ReleaseFiles() => SqliteConnection.ClearAllPools();

    public string FilePath { get; }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<LibraryEdition> Editions { get; }

    public IReadOnlyList<LibraryModel> Models { get; }

    public (int Documents, int Images) Count()
    {
        using var connection = Connect();
        return (Query(connection, $"SELECT count(DISTINCT doc) FROM version WHERE doc <> '{LibraryFormat.Legend}'", r => r.GetInt32(0)).First(),
            Query(connection, "SELECT count(*) FROM image", r => r.GetInt32(0)).First());
    }

    public IReadOnlyList<BuildProblem> Problems()
    {
        using var connection = Connect();
        return Query(connection, "SELECT edition, file, message FROM problem ORDER BY edition DESC, file", r => new BuildProblem(r.GetInt32(0), r.GetString(1), r.GetString(2)));
    }

    /// <summary>Whether <see cref="FindCar"/> can know anything: only with an ISTA.</summary>
    public bool HasVins { get; }

    /// <summary>
    /// The car with a chassis number (see <see cref="Vin.Parse"/>); null when it is not an E-series car or ISTA does not know
    /// it. The last seven characters alone can also be those of a later car: only the complete number tells them apart.
    /// </summary>
    public VinCar? FindCar(string vin)
    {
        if (!HasVins || vin.Length < Vin.ShortLength)
            return null;
        using var connection = Connect();
        // The range that starts last before the number
        return Query(connection, """
            SELECT t.code, t.chassis, t.engine, t.steering, t.name, r.month, t.gearbox, t.vin, r.last
            FROM (SELECT * FROM vin WHERE first <= $vin ORDER BY first DESC LIMIT 1) r JOIN vin_type t ON t.id = r.type
            """, r => (Car: new VinCar(r.GetString(0), r.GetString(1), r.GetString(2), (Steering)r.GetInt32(3), r.GetString(4), new DateOnly(r.GetInt32(5) / 100, r.GetInt32(5) % 100, 1),
                r.GetString(6) switch { "A" => true, "M" => false, _ => null }), Type: r.GetString(7), Last: r.GetString(8)), ("$vin", vin[^Vin.ShortLength..]))
            .Where(f => string.CompareOrdinal(vin[^Vin.ShortLength..], f.Last) <= 0 && (vin.Length < Vin.Length || IsType(vin[3..7], f.Type, f.Car.Type)))
            .Select(f => f.Car).FirstOrDefault();

        static bool IsType(string code, string expected, string type) => expected.Length == 0 || code == expected || code == type;
    }

    /// <summary>The model on the start page a car belongs to: the E38 and E39 are there twice, for the cars before and after 09/1998.</summary>
    public LibraryModel? ModelOf(VinCar car)
    {
        string month = car.BuildMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        string chassis = ManualModels.BodyOf(car.Chassis, car.Name) is { } body && Models.Any(m => m.Chassis.Contains(body)) ? body : car.Chassis;
        var models = Models.Where(m => m.Chassis.Contains(chassis)).OrderByDescending(m => m.From ?? "", StringComparer.Ordinal).ToList();
        return models.Find(m => string.CompareOrdinal(m.From ?? "", month) <= 0) ?? models.LastOrDefault();
    }

    /// <summary>Reads what the first car would have to wait for, in the background.</summary>
    public void Prepare() => _ = Task.Run(() =>
    {
        try
        {
            _ = fits.Value;
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            // The car that is opened first tries again, and can say so
        }
    });

    readonly bool HasFits;

    Dictionary<int, CarFit> ReadFits()
    {
        if (!HasFits)
            return [];
        using var connection = Connect();
        return Query(connection, "SELECT id, data FROM fit", r => (Id: r.GetInt32(0), Fit: CarFit.Read(r.GetString(1)))).ToDictionary(f => f.Id, f => f.Fit);
    }

    /// <summary>
    /// Whether a document or folder is meant for a car. ISTA knows it exactly; without it, or when it contradicts WDS
    /// about the series, the conditions in the name count.
    /// </summary>
    public bool Applies(string treeCode, string name, int fit, VehicleFilter filter)
    {
        if (filter.IsEmpty)
            return true;
        return fit > 0 && fits.Value.TryGetValue(fit, out var known) && known.Entries.Any(e => ChassisOf(treeCode).Contains(e.Chassis))
            ? known.Applies(filter, NeverIn(filter)) : LeafCondition.Applies(name, filter);
    }

    readonly Dictionary<(NeedKind, string), string> equipment;
    readonly Dictionary<string, TypeOptions> typeOptions;

    /// <summary>The options that are in the list of any type: of others ISTA does not say who could have them.</summary>
    readonly HashSet<string> listed;

    /// <summary>What an option, control unit or other equipment is called; the code when ISTA has no name for it.</summary>
    public string NameOf(NeedKind kind, string code) => equipment.GetValueOrDefault((kind, code)) is { Length: > 0 } name ? name : code;

    /// <summary>What a type could be ordered with; null when ISTA does not say, as with all cars before 2004.</summary>
    public TypeOptions? OptionsOf(string type) => typeOptions.GetValueOrDefault(type);

    /// <summary>Whether it is known what the car of the filter could be ordered with: the lists of many types only start some time after the cars.</summary>
    public bool KnowsOptionsOf(VehicleFilter filter) =>
        filter is { Type: { } type, BuildMonth: { } month } && OptionsOf(type) is { } options && month.Year * 100 + month.Month >= options.From;

    readonly System.Collections.Concurrent.ConcurrentDictionary<VehicleFilter, IReadOnlySet<string>> never = [];

    /// <summary>The options the car of the filter cannot have from the factory, unless the user says that it has them.</summary>
    IReadOnlySet<string>? NeverIn(VehicleFilter filter) => filter.ShowUnavailable || !KnowsOptionsOf(filter) ? null
        : never.GetOrAdd(filter, f => listed.Where(o => !OptionsOf(f.Type!)!.Codes.Contains(o) && f.Equipment?.Contains(o) != true).ToHashSet());

    public bool IsUnavailable(string option, VehicleFilter filter) => NeverIn(filter)?.Contains(option) == true;

    /// <summary>What the car must have for a document or folder; null: nothing, or it is not known.</summary>
    public Need? NeedOf(int fit, VehicleFilter filter) => fit > 0 && fits.Value.TryGetValue(fit, out var known) ? known.NeedOf(filter) : null;

    /// <summary>The options that some of the documents ask for, for one of these cars.</summary>
    public IReadOnlyList<string> OptionsIn(IEnumerable<int> documentFits, IReadOnlyList<string> chassis) =>
        documentFits.Distinct().Select(f => fits.Value.GetValueOrDefault(f)).OfType<CarFit>().SelectMany(f => f.Entries).Where(e => e.Need != null && chassis.Contains(e.Chassis))
            .Select(e => e.Need!).Distinct().SelectMany(n => n.Flatten()).Where(o => o.Kind == NeedKind.Option).Select(o => o.Code).Distinct().ToList();

    readonly Dictionary<string, HashSet<string>> chassis = [];

    HashSet<string> ChassisOf(string treeCode)
    {
        lock (chassis)
        {
            if (!chassis.TryGetValue(treeCode, out var found))
                chassis[treeCode] = found = Models.Where(m => m.TreeCode == treeCode).SelectMany(m => m.Chassis).ToHashSet();
            return found;
        }
    }

    /// <summary>The engines these cars were built with, according to ISTA; empty without it.</summary>
    public IReadOnlyList<string> EnginesOf(IReadOnlyList<string> chassis) =>
        fits.Value.Values.SelectMany(f => f.Entries).Where(e => e.Engine.Length > 0 && chassis.Contains(e.Chassis)).Select(e => e.Engine).Distinct().Order().ToList();

    /// <summary>The tree of a car in one edition, or merged from all of them (<paramref name="edition"/> null).</summary>
    public WdsNode? GetTree(string treeCode, int? edition)
    {
        lock (trees)
        {
            if (trees.TryGetValue((treeCode, edition ?? 0), out var cached))
                return cached;
            List<WdsNode> found;
            using (var connection = Connect())
            {
                found = Query(connection, """
                    SELECT edition, data FROM tree WHERE code = $code AND ($edition IS NULL OR edition = $edition) AND (edition = 0 OR $edition IS NOT NULL
                        OR NOT EXISTS (SELECT 1 FROM tree WHERE code = $code AND edition = 0)) ORDER BY edition DESC
                    """,
                    r => LibraryFormat.ReadTree(LibraryFormat.Unpack((byte[])r[1]), r.GetInt32(0)), ("$code", treeCode), ("$edition", edition));
            }
            if (found.Count == 0)
                return null;
            var tree = found[0];
            foreach (var older in found.Skip(1))
                tree = TreeMerger.Merge(tree, found[0].Edition, older, older.Edition);
            return trees[(treeCode, edition ?? 0)] = tree;
        }
    }

    /// <summary>The versions of a document, newest first; empty when no edition has the file.</summary>
    public IReadOnlyList<DocVersion> GetVersions(string docKey)
    {
        using var connection = Connect();
        return Query(connection, "SELECT v.edition, v.content, v.kind, c.title FROM version v JOIN content c ON c.id = v.content WHERE v.doc = $doc ORDER BY v.edition DESC",
            r => new DocVersion(r.GetInt32(0), r.GetInt64(1), (DocKind)r.GetInt32(2), r.GetString(3)), ("$doc", docKey));
    }

    public Diagram ReadDiagram(DocVersion version) => SvgDiagramReader.Read(ReadContent(version.ContentId));

    public WdsDocument ReadDocument(DocVersion version) =>
        ReadContent(version.ContentId) is var text && IstaPageReader.IsIstaPage(text) ? IstaPageReader.Read(text) : HtmlDocumentReader.Read(text);

    /// <summary>The pages of a document from the PDF manuals (those of the edition <see cref="LibraryEdition.Manuals"/>).</summary>
    /// <exception cref="InvalidDataException"/>
    public ManualSheets ReadSheets(DocVersion version) => ManualSheets.Read(ReadContent(version.ContentId));

    /// <summary>A PDF file of the manuals; null when the library does not have it.</summary>
    public byte[]? ReadManual(string name)
    {
        using var connection = Connect();
        return Query(connection, "SELECT data FROM manual WHERE name = $name", r => (byte[])r[0], ("$name", name)).FirstOrDefault();
    }

    /// <summary>Copies a film into a file, for the player; false when the library does not have it.</summary>
    public bool ExtractVideo(string name, string target)
    {
        if (!HasFits)
            return false;
        using var connection = Connect();
        if (Query(connection, "SELECT id FROM video WHERE name = $name", r => r.GetInt64(0), ("$name", name)) is not [var id, ..])
            return false;
        using var blob = new SqliteBlob(connection, "video", "data", id, readOnly: true);
        using var file = File.Create(target);
        blob.CopyTo(file);
        return true;
    }

    internal string ReadContent(long id)
    {
        using var connection = Connect();
        return LibraryFormat.Unpack(Query(connection, "SELECT data FROM content WHERE id = $id", r => (byte[])r[0], ("$id", id)).First());
    }

    /// <summary>A picture (PNG) as the edition has it, otherwise from the nearest other one; null when it is missing.</summary>
    public byte[]? ReadImage(string name, int edition)
    {
        using var connection = Connect();
        return Query(connection, "SELECT i.data FROM image_version v JOIN image i ON i.id = v.image WHERE v.name = $name ORDER BY abs(v.edition - $edition) LIMIT 1",
            r => (byte[])r[0], ("$name", Path.GetFileNameWithoutExtension(name)), ("$edition", edition)).FirstOrDefault();
    }

    /// <summary>What the symbols and wire colours mean; null in a library from before it was read in too.</summary>
    public Legend? ReadLegend()
    {
        if (GetVersions(LibraryFormat.Legend) is not [var version, ..])
            return null;
        using var connection = Connect();
        // Not ReadImage: that takes the name for a file with a path
        return LegendReader.Read(ReadContent(version.ContentId), name =>
            Query(connection, "SELECT i.data FROM image_version v JOIN image i ON i.id = v.image WHERE v.name = $name ORDER BY v.edition DESC LIMIT 1",
                r => (byte[])r[0], ("$name", LibraryFormat.Legend + name)).FirstOrDefault());
    }

    /// <summary>The diagrams of all cars in which a component or connector can be seen.</summary>
    public IReadOnlyList<string> DiagramsWith(string code)
    {
        using var connection = Connect();
        return Query(connection, "SELECT DISTINCT v.doc FROM mention m JOIN version v ON v.content = m.content WHERE m.code = $code", r => r.GetString(0), ("$code", code));
    }

    /// <summary>The documents (of all cars) whose text contains the words, best first.</summary>
    public IReadOnlyList<string> SearchText(string query, int limit = 20000)
    {
        if (ToFts(query) is not { } match)
            return [];
        using var connection = Connect();
        return Query(connection, """
            SELECT v.doc FROM (SELECT rowid AS id, rank AS score FROM content_text WHERE content_text MATCH $match ORDER BY rank LIMIT $limit) hit
            JOIN version v ON v.content = hit.id GROUP BY v.doc ORDER BY min(hit.score)
            """, r => r.GetString(0), ("$match", match), ("$limit", limit));
    }

    /// <summary>Components and documents of all cars by name; components and exact codes first.</summary>
    public IReadOnlyList<LibraryEntry> SearchEntries(string query, int limit = 3000)
    {
        if (ToFts(query) is not { } match)
            return [];
        using var connection = Connect();
        return Query(connection, $"""
            SELECT e.tree, e.code, e.doc, e.kind, e.name, {(HasFits ? "e.fit" : "0")} FROM entry_text t JOIN entry e ON e.id = t.rowid
            WHERE entry_text MATCH $match ORDER BY e.code = $code COLLATE NOCASE DESC, e.code IS NULL, rank LIMIT $limit
            """, r => new LibraryEntry(r.GetString(0), Text(r, 1), Text(r, 2), (DocKind)r.GetInt32(3), r.GetString(4), r.GetInt32(5)),
            ("$match", match), ("$code", query.Trim()), ("$limit", limit));
    }

    /// <summary>All words must occur, each as the beginning of a word. Null when there is nothing to search for.</summary>
    internal static string? ToFts(string query)
    {
        var words = SearchWord().Matches(query).Select(m => $"\"{m.Value}\"*").ToList();
        return words.Count == 0 ? null : string.Join(' ', words);
    }

    SqliteConnection Connect() => LibraryFormat.Open(FilePath, SqliteOpenMode.ReadOnly);

    static List<T> Query<T>(SqliteConnection connection, string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
            result.Add(read(reader));
        return result;
    }

    static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[*/_.-][\p{L}\p{N}]+)*")]
    private static partial Regex SearchWord();
}
