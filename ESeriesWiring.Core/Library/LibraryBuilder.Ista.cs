using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using BimmerDock.Ista;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Ista;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Library;

public static partial class LibraryBuilder
{
    sealed partial class Job
    {
        /// <summary>
        /// Reads the E-series part of ISTA: the documents that are in the tree of one of the cars, and newer versions of
        /// those WDS has.
        /// </summary>
        void ReadIsta(IstaSource source)
        {
            string name = NameOf(source);
            Report(name, BuildPhase.Models, 0, 1);
            StartEdition(LibraryEdition.Ista, source.Version, "ISTA", source.Date, "en");
            Execute("DELETE FROM fit; DELETE FROM document_fit; DELETE FROM video;" + LibraryFormat.Vins + LibraryFormat.Equipment);

            var index = IstaIndex.Read(source, IstaModels.All.SelectMany(m => m.Chassis).ToHashSet(), cancel);
            var wdsTrees = ReadWdsDocuments();
            var trees = new Dictionary<string, WdsNode>();
            foreach (var group in IstaModels.Groups)
            {
                if (index.BuildTree(group, cancel) is not { } tree)
                    continue;
                if (IstaModels.OtherHalf(group.Code) is { } half && wdsTrees.TryGetValue(half, out var other) && wdsTrees.TryGetValue(group.Code, out var own))
                    RemoveDocuments(tree, key => other.Contains(key) && !own.Contains(key));
                trees[group.Code] = tree;
            }
            var placed = trees.Values.SelectMany(t => t.Descendants()).Where(n => n.IsDocument).Select(n => n.DocKey!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var group in IstaModels.Groups.Where(g => trees.ContainsKey(g.Code)))
            {
                index.AddUnplaced(trees[group.Code], group, placed);
                index.AddBusDiagrams(trees[group.Code], group);
            }

            var wanted = trees.Values.SelectMany(t => t.Descendants()).Where(n => n.IsDocument).Select(n => n.DocKey!)
                .Concat(wdsTrees.Values.SelectMany(d => d)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chosen = index.Documents.Where(d => wanted.Contains(d.Key)).ToList();
            var pictures = IstaPictures.Read(source, chosen.Where(d => d.Kind != DocKind.Diagram).Select(d => d.Control).ToHashSet(), cancel);

            using var contents = new IstaContents(source);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var codes = new ConcurrentDictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            var used = new ConcurrentDictionary<string, long>();
            ReadDocuments(LibraryEdition.Ista, name, BuildPhase.Diagrams, chosen.Where(d => d.Kind == DocKind.Diagram).ToList(), document =>
            {
                string svg = contents.ReadText(document.Text) ?? throw new InvalidDataException("missing");
                var prepared = PrepareDiagram(document.Key, svg, SHA256.HashData(Encoding.UTF8.GetBytes(svg)), document.Kind);
                codes[document.Key] = prepared.Codes ?? [];
                return prepared with { Title = document.Title };
            }, d => d.Key, found);
            ReadDocuments(LibraryEdition.Ista, name, BuildPhase.Documents, chosen.Where(d => d.Kind != DocKind.Diagram).ToList(), document =>
            {
                string page = contents.ReadText(document.Text) ?? throw new InvalidDataException("missing");
                var own = pictures[document.Control].DistinctBy(p => p.Link).ToList();
                page = IstaPageReader.Prepare(page, own.Select(p => (p.Link, NameOf(p))));
                try
                {
                    var read = IstaPageReader.Read(page);
                    foreach (string picture in read.Images.Concat(read.Videos))
                    {
                        if (own.FirstOrDefault(p => NameOf(p) == picture) is { } known)
                            used[picture] = known.Id;
                    }
                    return new Prepared(document.Key, SHA256.HashData(Encoding.UTF8.GetBytes(page)), LibraryFormat.Pack(page), document.Title,
                        HtmlDocumentReader.PlainText(read), document.Kind);
                }
                catch (XmlException ex)
                {
                    throw new InvalidDataException(ex.Message, ex);
                }
            }, d => d.Key, found);

            var images = used.Where(u => !DocVideo.IsVideo(u.Key)).ToList();
            ReadImages(LibraryEdition.Ista, name, images, image =>
            {
                byte[] data = contents.ReadStream(image.Value) ?? throw new InvalidDataException("missing");
                return new Prepared(image.Key, SHA256.HashData(data), data);
            }, i => i.Key);
            ReadFilms(name, contents, used.Where(u => DocVideo.IsVideo(u.Key)).ToList());

            foreach (var tree in trees.Values)
            {
                // What could not be read is not offered
                RemoveDocuments(tree, key => !found.Contains(key));
                var named = tree.Descendants().Where(n => n.IsDocument).SelectMany(n => codes.GetValueOrDefault(n.DocKey!) ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
                IstaIndex.RemoveUnused(tree, named);
            }
            StoreEquipment(source, index, StoreIndex(index, trees, found));
            StoreVins(source);
        }

        /// <summary>What a picture or film is called in the library.</summary>
        static string NameOf(IstaPicture picture) => $"ista{picture.Id}{picture.Film}";

        /// <returns>The numbers of the fits that are in the library.</returns>
        IReadOnlyCollection<int> StoreIndex(IstaIndex index, Dictionary<string, WdsNode> trees, HashSet<string> found)
        {
            using (var insert = Command("INSERT INTO tree VALUES ($code, $edition, $data)", "$code", "$edition", "$data"))
            {
                foreach (var (code, tree) in trees)
                    Run(insert, code, LibraryEdition.Ista, LibraryFormat.Pack(LibraryFormat.WriteTree(tree)));
            }
            using (var insert = Command("INSERT INTO model VALUES ($code, $edition, $position, $tree, $series, $chassis, $from, $to, NULL)",
                "$code", "$edition", "$position", "$tree", "$series", "$chassis", "$from", "$to"))
            {
                int position = 0;
                foreach (var m in IstaModels.All.Where(m => trees.ContainsKey(m.Tree)))
                    Run(insert, m.Code, LibraryEdition.Ista, position++, m.Tree, m.Series, string.Join(' ', m.Chassis), m.From, m.To);
            }
            // The index has the rules of many pages that are not for these cars at all
            var used = trees.Values.SelectMany(t => t.Descendants()).Select(n => n.Fit).Concat(index.Documents.Where(d => found.Contains(d.Key)).Select(d => d.Fit)).ToHashSet();
            using (var insert = Command("INSERT INTO fit VALUES ($id, $data)", "$id", "$data"))
            {
                foreach (int fit in used.Where(f => f > 0).Order())
                    Run(insert, fit, index.Fits[fit - 1].Write());
            }
            using (var insert = Command("INSERT INTO document_fit VALUES ($doc, $fit)", "$doc", "$fit"))
            {
                foreach (var document in index.Documents.Where(d => d.Fit > 0 && found.Contains(d.Key)))
                    Run(insert, document.Key, document.Fit);
            }
            return used;
        }

        void StoreVins(IstaSource source)
        {
            var types = new Dictionary<IstaVins.CarType, int>();
            using var insertType = Command("INSERT INTO vin_type VALUES ($id, $code, $vin, $gearbox, $chassis, $engine, $steering, $name)",
                "$id", "$code", "$vin", "$gearbox", "$chassis", "$engine", "$steering", "$name");
            using var insert = Command("INSERT INTO vin VALUES ($first, $last, $type, $month)", "$first", "$last", "$type", "$month");
            foreach (var range in IstaVins.Read(source, cancel))
            {
                if (!types.TryGetValue(range.Type, out int type))
                {
                    types[range.Type] = type = types.Count + 1;
                    var t = range.Type;
                    Run(insertType, type, t.Code, t.Vin, t.Gearbox, t.Chassis, t.Engine, (int)t.Steering, t.Name);
                }
                Run(insert, range.First, range.Last, type, range.Month);
            }
        }

        void StoreEquipment(IstaSource source, IstaIndex index, IReadOnlyCollection<int> used)
        {
            var named = used.Where(f => f > 0).SelectMany(f => index.Fits[f - 1].Entries).Select(e => e.Need).OfType<Need>().Distinct().SelectMany(n => n.Flatten()).Select(o => (o.Kind, o.Code)).ToHashSet();
            using (var insert = Command("INSERT INTO equipment VALUES ($kind, $code, $name)", "$kind", "$code", "$name"))
            {
                foreach (var thing in named)
                    Run(insert, (int)thing.Kind, thing.Code, index.Equipment.Names[thing]);
            }
            // Only the options that some document asks for: the others make no difference
            var options = named.Where(n => n.Kind == NeedKind.Option).Select(n => n.Code).ToHashSet();
            using (var insert = Command("INSERT INTO type_option VALUES ($type, $month, $codes)", "$type", "$month", "$codes"))
            {
                foreach (var (type, list) in index.Equipment.ReadTypes(source, cancel))
                    Run(insert, type, list.From, string.Join(' ', list.Codes.Where(options.Contains).Order(StringComparer.Ordinal)));
            }
        }

        /// <summary>One after the other: a film can have 60 MB.</summary>
        void ReadFilms(string name, IstaContents contents, List<KeyValuePair<string, long>> films)
        {
            using var insert = Command("INSERT INTO video (name, data) VALUES ($name, $data)", "$name", "$data");
            for (int i = 0; i < films.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                Report(name, BuildPhase.Films, i, films.Count);
                if (contents.ReadStream(films[i].Value) is { } data)
                    Run(insert, films[i].Key, data);
                else
                    AddProblem(LibraryEdition.Ista, films[i].Key, "missing");
            }
        }

        /// <summary>The documents in the trees of the WDS editions, by tree.</summary>
        Dictionary<string, HashSet<string>> ReadWdsDocuments()
        {
            var result = new Dictionary<string, HashSet<string>>();
            using var select = Command($"SELECT code, edition, data FROM tree WHERE edition NOT IN ({LibraryFormat.Joint}, {LibraryEdition.Manuals}, {LibraryEdition.Ista})");
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                if (!result.TryGetValue(reader.GetString(0), out var keys))
                    result[reader.GetString(0)] = keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                keys.UnionWith(LibraryFormat.ReadTree(LibraryFormat.Unpack((byte[])reader[2]), reader.GetInt32(1)).Descendants().Where(n => n.IsDocument).Select(n => n.DocKey!));
            }
            return result;
        }

        static void RemoveDocuments(WdsNode folder, Func<string, bool> unwanted)
        {
            foreach (var child in folder.Children)
                RemoveDocuments(child, unwanted);
            // Components without documents stay for now: the diagrams may name them
            folder.Children.RemoveAll(c => c.IsDocument ? unwanted(c.DocKey!) : c.Children.Count == 0 && c.Code == null);
        }
    }
}
