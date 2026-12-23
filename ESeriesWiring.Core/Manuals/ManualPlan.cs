using System.Text.RegularExpressions;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Manuals;

/// <summary>A PDF file that is read in. What its documents are is only known once its pages were recognised, or from its bookmarks.</summary>
/// <param name="Name">What it is called in the library: "e30_87", "startcd/data/e46/m52b28/my1998/schematx/dme".</param>
/// <param name="Outline">Its bookmarks; empty for the scanned books and for many of the diagrams on the CDs.</param>
sealed record ManualFile(string Name, string Path, IReadOnlyList<PdfOutline> Outline)
{
    /// <summary>A whole book without bookmarks: its pages have to tell its sections. The files of the CDs are one document each.</summary>
    public bool IsScannedBook => Outline.Count == 0 && !Name.Contains('/');
}

/// <summary>An entry of the tree that is to be made: a folder, or a file (then it becomes a document or a folder of documents).</summary>
sealed record ManualEntry(string Name, ManualFile? File, IReadOnlyList<ManualEntry> Children)
{
    public IEnumerable<ManualFile> Files => Children.SelectMany(c => c.Files).Concat(File == null ? [] : [File]);
}

/// <summary>What is read from the manuals: the files with wiring diagrams, and where they belong in which car.</summary>
sealed partial class ManualPlan
{
    /// <summary>What is for the repair of the mechanics on the CDs, by the folders it is in.</summary>
    static readonly HashSet<string> NotWiring = new(StringComparer.OrdinalIgnoreCase)
        { "repinstr", "rep_inst", "spectool", "sp_tools", "tools", "tec_data", "torques", "tdtpazd", "diag", "gen_info" };

    readonly Dictionary<string, List<ManualEntry>> cars = [];
    readonly Dictionary<string, ManualFile> files = new(StringComparer.OrdinalIgnoreCase);

    ManualPlan()
    {
    }

    /// <summary>By the code of the tree.</summary>
    public IReadOnlyDictionary<string, List<ManualEntry>> Cars => cars;

    public IReadOnlyCollection<ManualFile> Files => files.Values;

    public IReadOnlyList<BuildFailure> Failures => failures;

    readonly List<BuildFailure> failures = [];

    public sealed record BuildFailure(string File, string Message);

    public static ManualPlan Make(ManualSource source, CancellationToken cancel)
    {
        var plan = new ManualPlan();
        foreach (var disc in source.Discs)
            plan.Add(disc, cancel);
        // Some books of 1998 are on the CD too, page by page the same but with bookmarks
        var onDisc = plan.files.Values.Where(f => IsBook(f.Outline)).DistinctBy(f => Path.GetFileName(f.Name)).ToDictionary(f => Path.GetFileName(f.Name), f => f.Path);
        foreach (var book in source.Books.Where(b => !(onDisc.TryGetValue(b.Name, out string? same) && PdfOutline.CountPages(same) == PdfOutline.CountPages(b.Path))))
        {
            var file = plan.files[book.Name] = new ManualFile(book.Name, book.Path, []);
            plan.Place(book.Car, new ManualEntry($"{book.Year} {book.Variant}".Trim(), file, []));
        }
        foreach (var entries in plan.cars.Values)
        {
            // The books by their years, then the parts of the CDs
            var sorted = entries.OrderBy(e => e.File == null).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
            entries.Clear();
            entries.AddRange(sorted);
        }
        return plan;
    }

    void Place(string car, ManualEntry entry)
    {
        if (!cars.TryGetValue(car, out var list))
            cars[car] = list = [];
        list.Add(entry);
    }

    void Add(ManualDisc disc, CancellationToken cancel)
    {
        IReadOnlyList<PdfOutline> contents;
        try
        {
            contents = PdfOutline.Read(disc.Contents);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            failures.Add(new BuildFailure(Path.GetFileName(disc.Contents), ex.Message));
            return;
        }
        var byCar = new Dictionary<string, List<ManualEntry>>();
        foreach (var top in contents)
        {
            cancel.ThrowIfCancellationRequested();
            Divide(top, []);
        }
        // Whole books are listed with the others of the car, parts of them in a folder of the CD
        foreach (var (car, entries) in byCar)
        {
            var rest = new List<ManualEntry>();
            foreach (var entry in JoinYears(entries))
            {
                if (entry.File == null && entry.Children.All(c => c.File is { } file && IsBook(file.Outline)))
                    entry.Children.ToList().ForEach(c => Place(car, c with { Name = YearFirst(c.Name) }));
                else
                    rest.Add(entry);
            }
            if (rest.Count > 0)
                Place(car, new ManualEntry(disc.Name == "tech_doc" ? "1996–1998 Emission-related systems" : "1998–2000 Engine, transmission and stability control", null, rest));
        }

        // An entry belongs to the car that all files below it are for; what is for several cars is divided further down
        void Divide(PdfOutline entry, IReadOnlyList<string> parents)
        {
            var own = CarsBelow(entry);
            if (own.Count == 0)
            {
                // Something for all cars of the folder above: "Circuit Descriptions"
                if (Convert(entry) is { } common)
                    parents.ToList().ForEach(c => Put(c, common));
            }
            else if (own.Count == 1)
            {
                foreach (var child in entry.Children)
                {
                    if (Convert(child) is { } part)
                        Put(own[0], part);
                }
            }
            else
            {
                foreach (var child in entry.Children)
                    Divide(child, own);
            }
        }

        void Put(string car, ManualEntry entry)
        {
            if (!byCar.TryGetValue(car, out var list))
                byCar[car] = list = [];
            list.Add(entry);
        }

        List<string> CarsBelow(PdfOutline entry) => entry.Descendants().Prepend(entry).Where(e => IsWiring(e.File)).Select(e => CarOf(e.File!, disc.Name)).OfType<string>().Distinct().ToList();

        ManualEntry? Convert(PdfOutline entry)
        {
            if (entry.File != null && IsWiring(entry.File))
                return FileOf(disc, entry.File) is { } file ? new ManualEntry(entry.Title, file, []) : null;
            var children = JoinYears(entry.Children.Select(Convert).OfType<ManualEntry>().ToList());
            return children.Count == 0 ? null : new ManualEntry(DateName().Replace(entry.Title, m => $"from {int.Parse(m.Groups[2].Value):00}/{m.Groups[1].Value}"), null, children);
        }
    }

    ManualFile? FileOf(ManualDisc disc, string relative)
    {
        string path = Path.GetFullPath(Path.Combine(disc.Folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        string name = disc.Name + "/" + Path.ChangeExtension(Path.GetRelativePath(disc.Folder, path), null).Replace(Path.DirectorySeparatorChar, '/').ToLowerInvariant();
        if (files.TryGetValue(name, out var known))
            return known;
        try
        {
            return files[name] = new ManualFile(name, path, PdfOutline.Read(path));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (failures.All(f => f.File != name))
                failures.Add(new BuildFailure(name, ex is FileNotFoundException or DirectoryNotFoundException ? "missing" : ex.Message));
            return null;
        }
    }

    static bool IsWiring(string? file) => file != null && file.Contains("data/", StringComparison.OrdinalIgnoreCase) && !file.Split('/', '\\').Any(NotWiring.Contains);

    /// <summary>The CDs begin a new state of the E38 and E39 where WDS does it too, with 09/1998. Null: for several cars.</summary>
    static string? CarOf(string file, string disc)
    {
        if (CarFolder().Match(file.Replace('\\', '/').ToLowerInvariant()) is not { Success: true } match)
            return null;
        string car = match.Groups[1].Value, body = match.Groups[2].Value;
        return car switch
        {
            "e38" or "e39" => car + (disc == "tech_doc" ? "old" : "new"),
            "e36" when body is "e36_5" or "e36_7" => body,
            // What the sedan, the Compact and the Z3 have in common
            "e36" when file.Contains("/intro/", StringComparison.OrdinalIgnoreCase) => null,
            "e36_5" or "e36_7" => car,
            "e36" or "e46" or "e31" => car,
            _ => null,
        };
    }

    /// <summary>"Z3 Roadster 1999, 2000" → "1999, 2000 Z3 Roadster", like the scanned books.</summary>
    static string YearFirst(string name) => Years().Match(name) is { Success: true } years ? $"{years.Value} {name.Remove(years.Index, years.Length).Trim()}".Trim() : name;

    /// <summary>"1999" and "2000" with the same files become "1999, 2000".</summary>
    static List<ManualEntry> JoinYears(List<ManualEntry> entries)
    {
        var result = new List<ManualEntry>();
        foreach (var entry in entries)
        {
            var year = Year().Match(entry.Name);
            int same = !year.Success ? -1 : result.FindIndex(r => Years().Replace(r.Name, "") == Years().Replace(entry.Name, "") && r.Files.Select(f => f.Name).SequenceEqual(entry.Files.Select(f => f.Name)));
            if (same < 0)
                result.Add(entry);
            else
                result[same] = result[same] with { Name = Years().Replace(result[same].Name, m => $"{m.Value}, {year.Value}", 1) };
        }
        return result;
    }

    /// <summary>A whole book, with its sections as bookmarks: "0670.2 Power Distribution".</summary>
    public static bool IsBook(IReadOnlyList<PdfOutline> outline) => outline.Count(o => o.Page != null && NumberedTitle().IsMatch(o.Title)) >= 5;

    /// <summary>The sections of a book according to its bookmarks.</summary>
    public static IReadOnlyList<ManualSection> SectionsOf(IReadOnlyList<PdfOutline> outline, int pageCount)
    {
        var starts = outline.Where(o => o.Page is { } page && page < pageCount).GroupBy(o => o.Page!.Value).Select(g => (Page: g.Key, g.First().Title)).OrderBy(s => s.Page).ToList();
        if (starts.Count == 0 || starts[0].Page > 0)
            starts.Insert(0, (0, ""));
        return starts.Select((s, i) =>
        {
            int end = i + 1 < starts.Count ? starts[i + 1].Page : pageCount;
            var number = NumberedTitle().Match(s.Title);
            return new ManualSection(number.Groups[1].Value, number.Success ? number.Groups[2].Value.Trim() : s.Title, s.Page, Enumerable.Repeat("", end - s.Page).ToList());
        }).ToList();
    }

    /// <summary>What the bookmarks say about each page, e.g. the fuses or connectors on it.</summary>
    public static IReadOnlyList<string> PageTitlesOf(IReadOnlyList<PdfOutline> outline, int pageCount)
    {
        const int Most = 6;
        var all = outline.SelectMany(o => o.Descendants().Prepend(o)).Where(o => o.Page != null && o.Title.Length > 0).ToLookup(o => o.Page!.Value, o => o.Title);
        return Enumerable.Range(0, pageCount).Select(p => all[p].Distinct().ToList()).Select(t => string.Join(" · ", t.Take(Most)) + (t.Count > Most ? " …" : "")).ToList();
    }

    /// <summary>The kind of a document by the names of its folders and its own.</summary>
    public static DocKind KindOf(string path) =>
        PinoutName().IsMatch(path) ? DocKind.Pinout
        : ConnectorName().IsMatch(path) ? DocKind.Connector
        : LocationName().IsMatch(path) ? DocKind.Location
        : DescriptionName().IsMatch(path) ? DocKind.Description
        : DocKind.Diagram;

    [GeneratedRegex(@"pin function|pin chart", RegexOptions.IgnoreCase)]
    private static partial Regex PinoutName();

    [GeneratedRegex(@"connector views|inline connectors", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectorName();

    [GeneratedRegex(@"component locat|location (views|chart)", RegexOptions.IgnoreCase)]
    private static partial Regex LocationName();

    [GeneratedRegex(@"circuit descr|introduction|how to use|symbols|\bindex\b|systematic troubleshooting|contents", RegexOptions.IgnoreCase)]
    private static partial Regex DescriptionName();

    [GeneratedRegex(@"^(\d{4}\.\d{1,2})\s*(.*)$")]
    private static partial Regex NumberedTitle();

    [GeneratedRegex(@"\b(?:19|20)\d\d(?:, (?:19|20)\d\d)*\b")]
    private static partial Regex Years();

    [GeneratedRegex(@"\b(?:19|20)\d\d\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"^((?:19|20)\d\d)_(\d{1,2})$")]
    private static partial Regex DateName();

    [GeneratedRegex(@"(?:^|/)data/(e\d\d(?:_[57](?=/))?)/(?:(e36_\d)(?!\d))?")]
    private static partial Regex CarFolder();
}
