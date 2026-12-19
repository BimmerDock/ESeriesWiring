using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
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
            StartEdition(IstaSource.Edition, source.Version, "ISTA", source.Date, "en");
            Execute("DELETE FROM fit; DELETE FROM document_fit; DELETE FROM video;");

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
                index.AddUnplaced(trees[group.Code], group, placed);

            var wanted = trees.Values.SelectMany(t => t.Descendants()).Where(n => n.IsDocument).Select(n => n.DocKey!)
                .Concat(wdsTrees.Values.SelectMany(d => d)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chosen = index.Documents.Where(d => wanted.Contains(d.Key)).ToList();
            var pictures = IstaIndex.ReadPictures(source, chosen.Where(d => d.Kind != DocKind.Diagram).Select(d => d.Control).ToHashSet(), cancel);

            using var contents = new IstaContents(source);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var codes = new ConcurrentDictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            var used = new ConcurrentDictionary<string, long>();
            ReadDocuments(IstaSource.Edition, name, BuildPhase.Diagrams, chosen.Where(d => d.Kind == DocKind.Diagram).ToList(), document =>
            {
                string svg = contents.ReadText(document.Text) ?? throw new InvalidDataException("missing");
                var prepared = PrepareDiagram(document.Key, svg, SHA256.HashData(Encoding.UTF8.GetBytes(svg)), document.Kind);
                codes[document.Key] = prepared.Codes ?? [];
                return prepared with { Title = document.Title };
            }, d => d.Key, found);
            ReadDocuments(IstaSource.Edition, name, BuildPhase.Documents, chosen.Where(d => d.Kind != DocKind.Diagram).ToList(), document =>
            {
                string page = contents.ReadText(document.Text) ?? throw new InvalidDataException("missing");
                var own = pictures[document.Control].DistinctBy(p => p.Link).ToList();
                page = IstaPageReader.Prepare(page, own.Select(p => (p.Link, p.Name)));
                try
                {
                    var read = IstaPageReader.Read(page);
                    foreach (string picture in read.Images.Concat(read.Videos))
                    {
                        if (own.FirstOrDefault(p => p.Name == picture) is { } known)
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
            ReadImages(IstaSource.Edition, name, images, image =>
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
            StoreIndex(index, trees, found);
        }

        void StoreIndex(IstaIndex index, Dictionary<string, WdsNode> trees, HashSet<string> found)
        {
            using (var insert = Command("INSERT INTO tree VALUES ($code, $edition, $data)", "$code", "$edition", "$data"))
            {
                foreach (var (code, tree) in trees)
                    Run(insert, code, IstaSource.Edition, LibraryFormat.Pack(LibraryFormat.WriteTree(tree)));
            }
            using (var insert = Command("INSERT INTO model VALUES ($code, $edition, $position, $tree, $series, $chassis, $from, $to, NULL)",
                "$code", "$edition", "$position", "$tree", "$series", "$chassis", "$from", "$to"))
            {
                int position = 0;
                foreach (var m in IstaModels.All.Where(m => trees.ContainsKey(m.Tree)))
                    Run(insert, m.Code, IstaSource.Edition, position++, m.Tree, m.Series, string.Join(' ', m.Chassis), m.From, m.To);
            }
            using (var insert = Command("INSERT INTO fit VALUES ($id, $data)", "$id", "$data"))
            {
                for (int i = 0; i < index.Fits.Count; i++)
                    Run(insert, i + 1, index.Fits[i].Write());
            }
            using (var insert = Command("INSERT INTO document_fit VALUES ($doc, $fit)", "$doc", "$fit"))
            {
                foreach (var document in index.Documents.Where(d => d.Fit > 0 && found.Contains(d.Key)))
                    Run(insert, document.Key, document.Fit);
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
                    AddProblem(IstaSource.Edition, films[i].Key, "missing");
            }
        }

        /// <summary>The documents in the trees of the WDS editions, by tree.</summary>
        Dictionary<string, HashSet<string>> ReadWdsDocuments()
        {
            var result = new Dictionary<string, HashSet<string>>();
            using var select = Command($"SELECT code, edition, data FROM tree WHERE edition NOT IN ({LibraryFormat.Joint}, {IstaSource.Edition})");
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
