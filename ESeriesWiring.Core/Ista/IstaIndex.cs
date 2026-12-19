using System.Text.RegularExpressions;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>A document of ISTA that is meant for an E-series car.</summary>
/// <param name="Key">Its name; the same one as in WDS, when that has the document too.</param>
/// <param name="Fit">The cars it is for: a number of <see cref="IstaIndex.Fits"/>, 0 for all.</param>
/// <param name="Control">Leads to its pictures.</param>
/// <param name="Text">Leads to its text.</param>
sealed record IstaDocument(string Key, DocKind Kind, string Title, int Fit, long Control, long Text, bool IsBusDiagram);

/// <summary>A picture or film of a page: the link in the page ("G1") and its number in ISTA.</summary>
/// <param name="Film">".mp4", ".wmv" or, for a picture, "".</param>
sealed record IstaPicture(string Link, long Id, string Film)
{
    public string Name => $"ista{Id}{Film}";
}

/// <summary>What ISTA has for a group of cars that share a tree.</summary>
/// <param name="Code">The tree: e87.</param>
/// <param name="From">First month of production as yyyyMM, when the group is only a part of the cars (E39 as of 09/1998).</param>
sealed record IstaGroup(string Code, IReadOnlyList<string> Chassis, int? From = null, int? To = null);

/// <summary>The index of ISTA: its documents for the E-series, the cars they are for, and the folders they are in.</summary>
sealed partial class IstaIndex
{
    // The top folders, and what WDS calls them
    static readonly Dictionary<long, string> Roots = new()
    {
        [5058306] = "Complete vehicle",
        [5216642] = "Component and signal information",
        [40113154] = "Service functions",
    };

    /// <summary>Folders with a name that does not say what is in them.</summary>
    static readonly Dictionary<string, string> Names = new() { ["Undefined signals"] = "Signals" };

    sealed record Folder(string Name, string? Code, int Fit, long Order);

    readonly Dictionary<long, IstaDocument> documents = [];
    readonly Dictionary<long, List<Folder>> folders = [];
    readonly Dictionary<long, List<long>> below = [];
    readonly Dictionary<long, List<long>> contents = [];
    readonly List<(string Name, long Id)> roots = [];

    // Signals have no documents, but the diagrams name them: the folder says what they are
    readonly HashSet<long> signalGroups = [];
    readonly Dictionary<long, string> signals = [];
    readonly List<CarFit> fits = [];
    readonly Dictionary<string, int> numbers = [];
    readonly Dictionary<int, string> carsOf = [];
    IReadOnlyDictionary<(string Chassis, string Engine, Steering Steering), (int From, int To)> production = null!;

    IstaIndex()
    {
    }

    /// <summary>Document n is for the cars of entry n - 1.</summary>
    public IReadOnlyList<CarFit> Fits => fits;

    /// <summary>The options, control units and other equipment that the fits name.</summary>
    public IstaEquipment Equipment { get; private set; } = null!;

    public IReadOnlyCollection<IstaDocument> Documents => documents.Values;

    /// <summary>The chassis with the months they were built in (yyyyMM; 0 when ISTA does not say).</summary>
    public IReadOnlyDictionary<string, (int From, int To)> Chassis { get; private set; } = null!;

    public static IstaIndex Read(IstaSource source, IReadOnlySet<string> chassis, CancellationToken cancel)
    {
        var index = new IstaIndex();
        using var connection = source.Open(IstaSource.Index);

        var found = new List<(long Id, string Key, DocKind Kind, string Title, byte[]? Rule, long Control, long Text, bool IsBusDiagram)>();
        foreach (var row in connection.Rows("""
            SELECT i.ID, i.IDENTIFIER, COALESCE(i.TITLE_ENGB, ''), r.RULE, c.ID, c.CONTENT_ENGB
            FROM XEP_INFOOBJECTS i JOIN XEP_IOCONTENTS c ON c.CONTROLID = i.ID LEFT JOIN XEP_RULES r ON r.ID = i.ID
            WHERE (i.INFOTYPE IN ('SSP', 'PIB', 'EBO', 'FUB', 'STA', 'MSM') OR i.IDENTIFIER LIKE 'BNT-BNT-%') AND c.CONTENT_ENGB IS NOT NULL
            """))
        {
            // "SSP-BTS-SP0000051784", "FUB-HIL-HI-110001-A08"
            string[] name = row.Text(1).Split('-', 3);
            // Not those for motorcycles, nor the notes about ISTA itself
            if (name.Length == 3 && !name[2].Contains("BIKE", StringComparison.OrdinalIgnoreCase) && !name[2].StartsWith("NED-NEWS", StringComparison.Ordinal))
                found.Add((row.Long(0), name[2], KindOf(name[0], name[1]), name[0] == "BNT" ? BusSystems : row.Text(2).Trim(), row.Blob(3), row.Long(4), row.Long(5), name[0] == "BNT"));
        }
        cancel.ThrowIfCancellationRequested();

        var objects = new List<(long Id, long Control, string Title, string Name, long Class, string? Code, bool Hidden, long Order, byte[]? Rule)>();
        foreach (var row in connection.Rows("""
            SELECT o.ID, o.CONTROLID, COALESCE(o.TITLE_ENGB, ''), COALESCE(o.NAME, ''), o.NODECLASS, o.GROBZEICHEN, o.VERSTECKT, o.SORT_ORDER, r.RULE
            FROM XEP_DIAGNOSISOBJECTS o LEFT JOIN XEP_RULES r ON r.ID = o.ID
            """))
            objects.Add((row.Long(0), row.LongOrNull(1) ?? 0, row.Text(2).Trim(), row.Text(3), row.Long(4), row.Text(5), row.LongOrNull(6) == 1, row.LongOrNull(7) ?? 0, row.Blob(8)));
        cancel.ThrowIfCancellationRequested();

        // Many documents have the same rule: each is only worked out once
        var rules = new Dictionary<string, IstaRule?>();
        foreach (byte[]? data in found.Select(f => f.Rule).Concat(objects.Select(o => o.Rule)))
        {
            if (data != null && !rules.ContainsKey(Convert.ToHexString(data)))
                rules[Convert.ToHexString(data)] = IstaRule.Parse(data);
        }
        index.Equipment = IstaEquipment.Read(connection, rules.Values.OfType<IstaRule>());
        var cars = IstaCars.Read(connection, chassis, rules.Values.OfType<IstaRule>(), index.Equipment.Codes, cancel);
        index.Chassis = cars.Chassis;
        index.production = cars.Production;
        var fitOf = new Dictionary<string, int>();
        foreach (var (key, fit) in rules.AsParallel().WithCancellation(cancel).Select(r => (r.Key, Fit: r.Value == null ? null : cars.Fit(r.Value))))
        {
            fitOf[key] = fit == null ? 0 : index.NumberOf(fit);
        }
        int FitOf(byte[]? rule) => rule == null ? 0 : fitOf[Convert.ToHexString(rule)];
        bool IsForNoCar(int fit) => fit > 0 && index.fits[fit - 1].Entries.Count == 0;

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // A few diagrams are there twice, as "SSP-SSP" and "SSP-BTS": the same ones
        foreach (var f in found.OrderBy(f => f.Id))
        {
            if (FitOf(f.Rule) is var fit && !IsForNoCar(fit) && names.Add(f.Key))
                index.documents[f.Id] = new IstaDocument(f.Key, f.Kind, f.Title, fit, f.Control, f.Text, f.IsBusDiagram);
        }

        foreach (var o in objects)
        {
            if (Roots.TryGetValue(o.Class, out string? root))
                index.roots.Add((root, o.Control == 0 ? o.Id : o.Control));
            if (o.Control == 0 || o.Hidden || FitOf(o.Rule) is var fit && IsForNoCar(fit))
                continue;
            string? code = string.IsNullOrWhiteSpace(o.Code) ? CodeName().Match(o.Name) is { Success: true } m ? m.Value.Replace('-', '*') : null : o.Code.Trim();
            string name = Names.GetValueOrDefault(o.Title) ?? (o.Title.Length > 0 ? o.Title : o.Name);
            if (o.Name.StartsWith("Signalnamen", StringComparison.Ordinal))
                index.signalGroups.Add(o.Control);
            else if (code == null && SignalName().Match(Plus().Replace(o.Name, "+")) is { Success: true } signal)
                index.signals.TryAdd(o.Control, signal.Groups[1].Value);
            if (code != null && !name.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                name = $"{code} {name}";
            if (!index.folders.TryGetValue(o.Control, out var list))
                index.folders[o.Control] = list = [];
            list.Add(new Folder(name.Replace('\t', ' '), code, FitOf(o.Rule), o.Order));
        }

        foreach (var row in connection.Rows("SELECT ID, DIAGNOSISOBJECTCONTROLID FROM XEP_REFDIAGNOSISTREE"))
            Add(index.below, row.Long(0), row.Long(1));
        foreach (var row in connection.Rows("SELECT ID, INFOOBJECTID FROM XEP_REFINFOOBJECTS WHERE LINK_TYPE_ID = 'DiagobjDocumentLink'"))
        {
            if (index.documents.TryGetValue(row.Long(1), out var document) && !document.IsBusDiagram)
                Add(index.contents, row.Long(0), row.Long(1));
        }
        return index;

        static void Add(Dictionary<long, List<long>> lists, long key, long value)
        {
            if (!lists.TryGetValue(key, out var list))
                lists[key] = list = [];
            if (!list.Contains(value))
                list.Add(value);
        }
    }

    int NumberOf(CarFit fit)
    {
        string text = fit.Write();
        if (!numbers.TryGetValue(text, out int number))
        {
            fits.Add(fit);
            numbers[text] = number = fits.Count;
        }
        return number;
    }

    /// <summary>The cars of a fit as text, whatever they must have besides.</summary>
    string CarsOf(int fit)
    {
        if (!carsOf.TryGetValue(fit, out string? text))
            carsOf[fit] = text = fit == 0 ? "" : IstaCars.WithoutNeeds(fits[fit - 1]).Write();
        return text;
    }

    static DocKind KindOf(string type, string subtype) => type switch
    {
        "SSP" or "BNT" => DocKind.Diagram,
        "EBO" => DocKind.Location,
        "STA" => DocKind.Connector,
        "PIB" => DocKind.Pinout,
        "FUB" => subtype switch { "SOW" => DocKind.Values, "HIL" => DocKind.Help, "FPA" => DocKind.Check, _ => DocKind.Description },
        "MSM" => DocKind.Help,
        _ => DocKind.Other,
    };

    /// <summary>The pictures and films of the documents: for each document (by its control number) the link in it and the number of the picture.</summary>
    public static ILookup<long, IstaPicture> ReadPictures(IstaSource source, IReadOnlySet<long> wanted, CancellationToken cancel)
    {
        using var connection = source.Open(IstaSource.Index);
        var known = new Dictionary<long, (long Content, string Film)>();
        foreach (var row in connection.Rows("SELECT ID, CONTENT_ENGB, INFORMATIONSFORMAT FROM XEP_INFOSEGMENTS WHERE CONTENT_ENGB IS NOT NULL"))
        {
            string? film = row.Text(2) is var format && format.Contains("PNG") ? "" : format.Contains("MP4") ? ".mp4" : format.Contains("WMV") ? ".wmv" : null;
            if (film != null)
                known[row.Long(0)] = (row.Long(1), film);
        }
        // One by one: joining the two tables takes SQLite minutes
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT LINKID, BAUSTEINID FROM XEP_REFINFOSEGMENTS WHERE ID = $id";
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        var result = new List<(long Control, IstaPicture Picture)>();
        foreach (long control in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            id.Value = control;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0) && known.TryGetValue(reader.GetInt64(1), out var segment))
                    result.Add((control, new IstaPicture(reader.GetString(0), segment.Content, segment.Film)));
            }
        }
        return result.ToLookup(r => r.Control, r => r.Picture);
    }

    // ---- The tree ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The tree of a group of cars as ISTA has it; null when it has nothing for them. Components and signals without
    /// documents are in it too, those of all BMWs: see <see cref="RemoveUnused"/>.
    /// </summary>
    public WdsNode? BuildTree(IstaGroup group, CancellationToken cancel)
    {
        var chassis = group.Chassis.ToHashSet();
        int from = group.From is { } f ? FitEntry.Months(f) : 0, to = group.To is { } t ? FitEntry.Months(t) : CarFit.Always;
        // The cars of the group a fit is for, as numbers
        var kinds = production.Keys.Where(k => chassis.Contains(k.Chassis)).Select((k, i) => (k, i)).ToDictionary(k => k.k, k => k.i);
        var masks = new Dictionary<int, HashSet<int>?> { [0] = null };
        var names = new Dictionary<IstaDocument, string>();
        var root = new WdsNode { Name = string.Join(' ', group.Chassis), Edition = IstaSource.Edition };
        var path = new HashSet<long>();
        foreach (var (name, id) in roots)
        {
            var top = new WdsNode { Name = name, Edition = IstaSource.Edition };
            // The first level are the platforms (PL2…): a car only has one
            foreach (long platform in below.GetValueOrDefault(id) ?? [])
            {
                foreach (var folder in folders.GetValueOrDefault(platform) ?? [])
                {
                    if (Narrow(null, folder.Fit, out var cars))
                        Fill(top, platform, cars);
                }
            }
            if (top.Children.Count > 0)
                root.Children.Add(top);
        }
        return root.Descendants().Any(n => n.IsDocument) ? root : null;

        void Fill(WdsNode target, long id, HashSet<int>? cars)
        {
            cancel.ThrowIfCancellationRequested();
            // ISTA has folders that contain themselves
            if (!path.Add(id))
                return;
            foreach (long child in below.GetValueOrDefault(id) ?? [])
            {
                foreach (var folder in folders.GetValueOrDefault(child) ?? [])
                {
                    if (!Narrow(cars, folder.Fit, out var left))
                        continue;
                    string? signal = signalGroups.Contains(id) && folder.Code == null ? signals.GetValueOrDefault(child) : null;
                    var node = new WdsNode
                    {
                        Name = signal == null ? folder.Name : $"{signal} {folder.Name}",
                        Code = signal ?? folder.Code,
                        Fit = folder.Fit,
                        Edition = IstaSource.Edition,
                    };
                    Fill(node, child, left);
                    if (node.Children.Count > 0 || node.Code != null)
                        target.Children.Add(node);
                }
            }
            foreach (long key in contents.GetValueOrDefault(id) ?? [])
            {
                var document = documents[key];
                if (!Narrow(cars, document.Fit, out _) || target.Children.Any(c => c.DocKey == document.Key))
                    continue;
                if (!names.TryGetValue(document, out string? name))
                    names[document] = name = NameOf(document, chassis);
                target.Children.Add(new WdsNode { Name = name, DocKey = document.Key, Kind = document.Kind, Fit = document.Fit, Edition = IstaSource.Edition });
            }
            path.Remove(id);
            // "Steering" for one steering system, "Steering" for the other
            foreach (var same in target.Children.Where(c => !c.IsDocument && c.Children.Count > 0).GroupBy(c => c.Name).Where(g => g.Count() > 1).ToList())
            {
                var waiting = same.ToList();
                foreach (var node in same)
                {
                    waiting.Remove(node);
                    int at = target.Children.IndexOf(node);
                    target.Children.RemoveAt(at);
                    string name = node.Name + Conditions(node.Fit, chassis);
                    int first = target.Children.FindIndex(c => !c.IsDocument && c.Name == name && !waiting.Contains(c) && CarsOf(c.Fit) == CarsOf(node.Fit));
                    if (first < 0)
                    {
                        target.Children.Insert(at, Renamed(node, name, node.Fit));
                        continue;
                    }
                    // "Headlight" with xenon light and "Headlight" without: the folder is for both
                    var joint = target.Children[first];
                    if (joint.Fit != node.Fit)
                        target.Children[first] = joint = Renamed(joint, name, NumberOf(new CarFit(fits[joint.Fit - 1].Entries.Concat(fits[node.Fit - 1].Entries).Distinct().ToList())));
                    joint.Children.AddRange(node.Children.Where(c => !c.IsDocument || joint.Children.All(f => f.DocKey != c.DocKey)));
                }
            }
        }

        static WdsNode Renamed(WdsNode node, string name, int fit)
        {
            var result = new WdsNode { Name = name, Code = node.Code, Fit = fit, Edition = node.Edition };
            result.Children.AddRange(node.Children);
            return result;
        }

        // False when nothing of the group is left
        bool Narrow(HashSet<int>? cars, int fit, out HashSet<int>? left)
        {
            if (!masks.TryGetValue(fit, out var own))
            {
                masks[fit] = own = fits[fit - 1].Entries.Where(e => chassis.Contains(e.Chassis) && e.To >= from && e.From <= to)
                    .Select(e => kinds[(e.Chassis, e.Engine, e.Steering)]).ToHashSet();
            }
            left = own == null ? cars : cars == null ? own : own.IsSupersetOf(cars) ? cars : own.Intersect(cars).ToHashSet();
            return left == null || left.Count > 0;
        }
    }

    static readonly (DocKind Kind, string Name)[] MoreFolders =
    [
        (DocKind.Diagram, "Wiring diagrams"), (DocKind.Location, "Installation locations"), (DocKind.Connector, "Connector views"), (DocKind.Pinout, "Pin assignments"),
        (DocKind.Description, "Functional descriptions"), (DocKind.Check, "Checks"), (DocKind.Values, "Nominal values"), (DocKind.Help, "Help"),
    ];

    /// <summary>
    /// The documents for the cars of a group that ISTA has in no folder at all, because it only offers them with a fault
    /// or a service function: they get a folder of their own.
    /// </summary>
    /// <param name="placed">The documents that are in the tree of any of the cars.</param>
    public void AddUnplaced(WdsNode tree, IstaGroup group, IReadOnlySet<string> placed)
    {
        var chassis = group.Chassis.ToHashSet();
        int from = group.From is { } f ? FitEntry.Months(f) : 0, to = group.To is { } t ? FitEntry.Months(t) : CarFit.Always;
        var more = new WdsNode { Name = "More documents", Edition = IstaSource.Edition };
        foreach (var kind in documents.Values.Where(d => d.Fit > 0 && !d.IsBusDiagram && !placed.Contains(d.Key) && IsMeantFor(fits[d.Fit - 1])).GroupBy(d => d.Kind)
                     .OrderBy(k => Array.FindIndex(MoreFolders, m => m.Kind == k.Key)))
        {
            var folder = new WdsNode { Name = MoreFolders.FirstOrDefault(m => m.Kind == kind.Key).Name ?? "Other", Edition = IstaSource.Edition };
            folder.Children.AddRange(kind.Select(d => new WdsNode { Name = NameOf(d, chassis), DocKey = d.Key, Kind = d.Kind, Fit = d.Fit, Edition = IstaSource.Edition })
                .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase));
            more.Children.Add(folder);
        }
        if (more.Children.Count > 0)
            tree.Children.Add(more);

        // A rule that lets pass both the E38 and the E90 does not really name a car: these are texts for later series
        bool IsMeantFor(CarFit fit) => fit.Entries.Any(e => chassis.Contains(e.Chassis) && e.To >= from && e.From <= to)
            && !(fit.Entries.Any(e => e.Chassis is "E38" or "E39") && fit.Entries.Any(e => e.Chassis is "E70" or "E90"));
    }

    /// <summary>The bus diagrams ("BNT-BNT-E90_09_2008") have no title of their own, only a German one that is the same for all.</summary>
    const string BusSystems = "Bus systems";

    /// <summary>
    /// The overviews of the control units and the buses between them. ISTA only shows them in the test of the car, so they
    /// get a folder of their own.
    /// </summary>
    public void AddBusDiagrams(WdsNode tree, IstaGroup group)
    {
        var chassis = group.Chassis.ToHashSet();
        int from = group.From is { } f ? FitEntry.Months(f) : 0, to = group.To is { } t ? FitEntry.Months(t) : CarFit.Always;
        var folder = new WdsNode { Name = BusSystems, Edition = IstaSource.Edition };
        folder.Children.AddRange(documents.Values.Where(d => d.IsBusDiagram && d.Fit > 0 && fits[d.Fit - 1].Entries.Any(e => chassis.Contains(e.Chassis) && e.To >= from && e.From <= to))
            .Select(d => (Document: d, Chassis: fits[d.Fit - 1].Entries.Select(e => e.Chassis).Where(chassis.Contains).Distinct().Order().ToList()))
            .OrderBy(d => d.Chassis[0], StringComparer.Ordinal).ThenBy(d => BusDiagramMonth().Replace(d.Document.Key, "$2$1"), StringComparer.Ordinal)
            .Select(d => new WdsNode
            {
                // The engines do not matter: ISTA only divides these by the month
                Name = BusSystems + (d.Chassis.Count < chassis.Count ? $" ({string.Join('/', d.Chassis)})" : "")
                    + (BusDiagramMonth().Match(d.Document.Key) is { Success: true } m ? $" (as of {m.Groups[2].Value}_{m.Groups[1].Value})" : ""),
                DocKey = d.Document.Key,
                Kind = d.Document.Kind,
                Fit = d.Document.Fit,
                Edition = IstaSource.Edition,
            }));
        if (folder.Children.Count > 0)
            tree.Children.Insert(0, folder);
    }

    /// <summary>Leaves only those components and signals without documents that the diagrams of the tree name.</summary>
    public static void RemoveUnused(WdsNode folder, IReadOnlySet<string> named)
    {
        foreach (var child in folder.Children)
            RemoveUnused(child, named);
        folder.Children.RemoveAll(c => !c.IsDocument && c.Children.Count == 0 && (c.Code == null || !named.Contains(c.Code)));
    }

    /// <summary>
    /// The title with the cars the document is for, as WDS writes it: many diagrams have the same title, and only
    /// differ in the cars.
    /// </summary>
    string NameOf(IstaDocument document, IReadOnlySet<string> chassis)
    {
        string title = document.Title.Length > 0 ? document.Title.Replace('\t', ' ') : document.Key;
        return document.Kind is DocKind.Diagram or DocKind.Description or DocKind.Check or DocKind.Values or DocKind.Help ? title + Conditions(document.Fit, chassis) : title;
    }

    /// <summary>" (E90/E91) (N52/N53 engine) (as of 2007_03)": what a fit says about the cars of a group, in the brackets of WDS.</summary>
    string Conditions(int fit, IReadOnlySet<string> chassis)
    {
        var entries = fit == 0 ? [] : fits[fit - 1].Entries.Where(e => chassis.Contains(e.Chassis)).ToList();
        if (entries.Count == 0)
            return "";
        var conditions = new List<string>();

        string[] own = entries.Select(e => e.Chassis).Distinct().Order().ToArray();
        if (own.Length < chassis.Count)
            conditions.Add(string.Join('/', own));

        var all = production.Keys.Where(k => own.Contains(k.Chassis) && k.Engine.Length > 0).Select(k => k.Engine).ToHashSet();
        string[] engines = entries.Select(e => e.Engine).Where(e => e.Length > 0).Distinct().Order().ToArray();
        if (engines.Length > 0 && engines.Length < all.Count)
        {
            int diesel = engines.Count(Engines.IsDiesel);
            conditions.Add(engines.Length > 1 && diesel == engines.Length && diesel == all.Count(Engines.IsDiesel) ? "Diesel engine"
                : engines.Length > 1 && diesel == 0 && engines.Length == all.Count(e => !Engines.IsDiesel(e)) ? "Petrol engine"
                : string.Join('/', engines) + " engine");
        }

        string other = "";
        if (entries.All(e => e.Steering == entries[0].Steering) && entries[0].Steering != Steering.Unknown
            && production.Keys.Any(k => own.Contains(k.Chassis) && k.Steering != entries[0].Steering && k.Steering != Steering.Unknown))
            other = entries[0].Steering == Steering.Left ? "left-hand drive" : "right-hand drive";
        // Only what is later than the first or earlier than the last of these cars is worth mentioning
        var built = entries.Select(e => production[(e.Chassis, e.Engine, e.Steering)]).ToList();
        int from = entries.Min(e => e.From), to = entries.Max(e => e.To);
        if (from > built.Min(b => b.From))
            other += $" as of {Month(from)}";
        if (to < built.Max(b => b.To))
            other += $" up to {Month(to)}";
        if (other.Length > 0)
            conditions.Add(other.Trim());
        return string.Concat(conditions.Select(c => $" ({c})"));

        static string Month(int months) => $"{(months - 1) / 12}_{(months - 1) % 12 + 1:00}";
    }

    /// <summary>"SIAHR-_Signal_Gasgenerator…", "ANT_6A_Antennensignal": the signal, then a German word.</summary>
    [GeneratedRegex(@"^(.+?)_(?=\p{Lu}\p{Ll}{2})")]
    private static partial Regex SignalName();

    /// <summary>"E90_09_2008": the first month of the cars the diagram is for.</summary>
    [GeneratedRegex(@"^.*_(\d\d)_(\d{4})$")]
    private static partial Regex BusDiagramMonth();

    [GeneratedRegex(@"_?plus(?=_)")]
    private static partial Regex Plus();

    /// <summary>"A96b_Cabrioverdeckmodul", "A223-2B"</summary>
    [GeneratedRegex(@"^[A-Z]{1,2}\d{1,6}[a-z]{0,2}(?:[*-]\d+[A-Z]+)?(?=$|[ _])")]
    private static partial Regex CodeName();
}
