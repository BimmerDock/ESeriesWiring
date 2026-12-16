using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Wds;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Library;

public enum BuildPhase
{
    Models,
    Diagrams,
    Documents,
    Images,
    Index,
}

/// <param name="Version">The edition being read ("15.0").</param>
/// <param name="Fraction">0…1 over the whole job.</param>
public sealed record BuildProgress(string Version, BuildPhase Phase, int Done, int Total, double Fraction);

/// <summary>A file of the original that is damaged or missing; it never stops the import.</summary>
public sealed record BuildProblem(int Edition, string File, string Message);

public sealed record BuildResult(int Documents, int Images, IReadOnlyList<BuildProblem> Problems, TimeSpan Duration);

/// <summary>
/// Reads WDS editions into a library file. Works on a temporary file next to the target, which only replaces the target
/// when everything is done: a cancelled or failed import leaves the old library as it was. The WDS folders are only read.
/// </summary>
public static partial class LibraryBuilder
{
    const string TemporarySuffix = ".building";

    /// <param name="keep">Add to the existing library instead of replacing it; its editions must not be among the sources.</param>
    public static BuildResult Build(string target, IReadOnlyList<WdsSource> sources, bool keep, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        var started = DateTime.UtcNow;
        string temporary = target + TemporarySuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        File.Delete(temporary);
        try
        {
            if (keep)
                File.Copy(target, temporary);
            BuildResult result;
            using (var connection = LibraryFormat.Open(temporary, SqliteOpenMode.ReadWriteCreate, pooled: false))
                result = new Job(connection, sources, progress, cancel).Run(create: !keep);
            File.Move(temporary, target, overwrite: true);
            return result with { Duration = DateTime.UtcNow - started };
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Adds the explanation of the symbols to a library from before it was read in with the rest; false when the WDS lacks it.</summary>
    public static bool AddLegend(string library, WdsSource source)
    {
        using var connection = LibraryFormat.Open(library, SqliteOpenMode.ReadWrite, pooled: false);
        using var transaction = connection.BeginTransaction();
        bool added = new Job(connection, [source], null, CancellationToken.None).ReadLegend(source);
        transaction.Commit();
        return added;
    }

    sealed record Prepared(string Name, byte[] Hash, byte[] Data, string Title = "", string Body = "", DocKind Kind = DocKind.Other, string[]? Codes = null, string? Problem = null);

    sealed class Job(SqliteConnection connection, IReadOnlyList<WdsSource> sources, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        readonly List<BuildProblem> problems = [];
        int documents, images, current;

        public BuildResult Run(bool create)
        {
            Execute("PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF; PRAGMA temp_store = MEMORY; PRAGMA cache_size = -200000;");
            if (create)
                Execute($"PRAGMA page_size = 8192; PRAGMA application_id = {LibraryFormat.ApplicationId}; PRAGMA user_version = {LibraryFormat.Version};" + LibraryFormat.Schema);
            using var transaction = connection.BeginTransaction();
            foreach (var source in sources)
            {
                ReadEdition(source);
                current++;
            }
            Report(sources[^1], BuildPhase.Index, 0, 1);
            IndexEntries();
            transaction.Commit();
            Execute("PRAGMA optimize;");
            return new BuildResult(documents, images, problems, TimeSpan.Zero);
        }

        void ReadEdition(WdsSource source)
        {
            Report(source, BuildPhase.Models, 0, 1);
            using (var insert = Command("INSERT INTO edition VALUES ($id, $version, $disc, $date, $language, $imported)", "$id", "$version", "$disc", "$date", "$language", "$imported"))
                Run(insert, source.Edition, source.Version, source.Disc, source.Date, source.Language, DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture));

            var models = WdsModelReader.Read(source.LanguageFolder);
            if (models.Count == 0)
                throw new InvalidDataException($"No models in {source.LanguageFolder}");
            using (var insert = Command("INSERT INTO model VALUES ($code, $edition, $position, $tree, $series, $chassis, $from, $to, $picture)",
                "$code", "$edition", "$position", "$tree", "$series", "$chassis", "$from", "$to", "$picture"))
            {
                int position = 0;
                foreach (var m in models)
                    Run(insert, m.Code, source.Edition, position++, m.TreeCode, m.Series, string.Join(' ', m.Chassis), m.From, m.To, m.Picture == null ? null : File.ReadAllBytes(m.Picture));
            }

            // The type of a document is the icon of its tree entry; pages without one tell it themselves
            var kinds = new Dictionary<string, DocKind>(StringComparer.OrdinalIgnoreCase);
            string diagrams = Path.Combine(source.LanguageFolder, "svg", "sp"), pages = Path.Combine(source.LanguageFolder, "zinfo");
            var files = FilesIn(diagrams, "*.svgz").Concat(FilesIn(pages, "*.htm")).Select(f => Path.GetFileNameWithoutExtension(f)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dead = new HashSet<DeadLink>();
            using (var insert = Command("INSERT INTO tree VALUES ($code, $edition, $data)", "$code", "$edition", "$data"))
            {
                foreach (string code in models.Select(m => m.TreeCode).Distinct())
                {
                    cancel.ThrowIfCancellationRequested();
                    var tree = WdsTreeReader.ReadZip(Path.Combine(source.LanguageFolder, code, "tree", "files.zip"));
                    dead.UnionWith(DeadLinks.Repair(tree, files));
                    foreach (var leaf in tree.Descendants().Where(n => n.IsDocument))
                        kinds.TryAdd(leaf.DocKey!, leaf.Kind);
                    Run(insert, code, source.Edition, LibraryFormat.Pack(LibraryFormat.WriteTree(tree)));
                }
            }

            foreach (var link in dead.DistinctBy(d => d.DocKey))
                AddProblem(source, $"{link.Folder} ({link.DocKey})", "missing");

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReadDocuments(source, BuildPhase.Diagrams, diagrams, "*.svgz", f => PrepareDiagram(f, kinds), found);
            ReadDocuments(source, BuildPhase.Documents, pages, "*.htm", f => PreparePage(f, kinds), found);
            ReadImages(source);
            ReadLegend(source);
        }

        public bool ReadLegend(WdsSource source)
        {
            if (LegendReader.ReadFiles(source.LanguageFolder) is not { } legend)
                return false;
            StoreDocument(LibraryFormat.Legend, legend.Html);
            foreach (var (name, data) in legend.Pictures)
                StoreImage(LibraryFormat.Legend + name, data);
            return true;

            void StoreDocument(string name, string text)
            {
                using var find = Command("SELECT id FROM content WHERE hash = $hash", "$hash");
                using var insert = Command("INSERT INTO content (hash, title, data) VALUES ($hash, '', $data) RETURNING id", "$hash", "$data");
                using var insertVersion = Command("INSERT OR REPLACE INTO version VALUES ($doc, $edition, $content, $kind)", "$doc", "$edition", "$content", "$kind");
                byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
                long id = (long?)Scalar(find, hash) ?? (long)Scalar(insert, hash, LibraryFormat.Pack(text))!;
                Run(insertVersion, name, source.Edition, id, (int)DocKind.Other);
            }

            void StoreImage(string name, byte[] data)
            {
                using var find = Command("SELECT id FROM image WHERE hash = $hash", "$hash");
                using var insert = Command("INSERT INTO image (hash, data) VALUES ($hash, $data) RETURNING id", "$hash", "$data");
                using var insertVersion = Command("INSERT OR REPLACE INTO image_version VALUES ($name, $edition, $image)", "$name", "$edition", "$image");
                byte[] hash = SHA256.HashData(data);
                long id = (long?)Scalar(find, hash) ?? (long)Scalar(insert, hash, data)!;
                Run(insertVersion, name, source.Edition, id);
            }
        }

        void ReadDocuments(WdsSource source, BuildPhase phase, string folder, string pattern, Func<string, Prepared> prepare, HashSet<string> found)
        {
            using var findContent = Command("SELECT id FROM content WHERE hash = $hash", "$hash");
            using var insertContent = Command("INSERT INTO content (hash, title, data) VALUES ($hash, $title, $data) RETURNING id", "$hash", "$title", "$data");
            using var insertText = Command("INSERT INTO content_text (rowid, title, body) VALUES ($id, $title, $body)", "$id", "$title", "$body");
            using var insertMention = Command("INSERT INTO mention VALUES ($code, $content)", "$code", "$content");
            using var insertVersion = Command("INSERT INTO version VALUES ($doc, $edition, $content, $kind)", "$doc", "$edition", "$content", "$kind");
            ForEachFile(source, phase, folder, pattern, prepare, doc =>
            {
                if (doc.Problem != null)
                    AddProblem(source, doc.Name, doc.Problem);
                if (!found.Add(doc.Name))
                    return;
                long? id = (long?)Scalar(findContent, doc.Hash);
                if (id == null)
                {
                    id = (long)Scalar(insertContent, doc.Hash, doc.Title, doc.Data)!;
                    Run(insertText, id, doc.Title, doc.Body);
                    foreach (string code in doc.Codes ?? [])
                        Run(insertMention, code, id);
                }
                Run(insertVersion, doc.Name, source.Edition, id, (int)doc.Kind);
                documents++;
            });
        }

        static Prepared PrepareDiagram(string file, Dictionary<string, DocKind> kinds)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            byte[] raw = File.ReadAllBytes(file);
            if (raw is [0x1F, 0x8B, ..])
            {
                using var gzip = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                gzip.CopyTo(plain);
                raw = plain.ToArray();
            }
            string svg = Decode(raw);
            string title = "", body = "";
            string? problem = null;
            try
            {
                var diagram = SvgDiagramReader.Read(svg);
                title = diagram.Title;
                body = string.Join('\n', diagram.Texts.Select(t => t.Text).Distinct());
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                problem = ex.Message;
            }
            return new Prepared(name, SHA256.HashData(raw), LibraryFormat.Pack(svg), title, body,
                kinds.GetValueOrDefault(name, DocKind.Diagram), SvgDiagramReader.FindCodes(svg).ToArray(), problem);
        }

        static Prepared PreparePage(string file, Dictionary<string, DocKind> kinds)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string html = Decode(File.ReadAllBytes(file));
            var page = HtmlDocumentReader.Read(html);
            var kind = kinds.TryGetValue(name, out var k) ? k : DocKinds.FromMeta(HtmlDocumentReader.ReadMeta(html));
            // The head only differs in titles and dates between editions: the body decides whether a page is the same
            int start = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            string body = start < 0 ? html : html[start..];
            return new Prepared(name, SHA256.HashData(Encoding.UTF8.GetBytes(LineEnds().Replace(body, "\n"))), LibraryFormat.Pack(body), page.Title,
                HtmlDocumentReader.PlainText(page), kind, null, page.IsTruncated ? "truncated" : null);
        }

        void ReadImages(WdsSource source)
        {
            using var find = Command("SELECT id FROM image WHERE hash = $hash", "$hash");
            using var insert = Command("INSERT INTO image (hash, data) VALUES ($hash, $data) RETURNING id", "$hash", "$data");
            using var insertVersion = Command("INSERT OR IGNORE INTO image_version VALUES ($name, $edition, $image)", "$name", "$edition", "$image");
            ForEachFile(source, BuildPhase.Images, source.ImageFolder, "*.png", file =>
            {
                byte[] data = File.ReadAllBytes(file);
                return new Prepared(Path.GetFileNameWithoutExtension(file), SHA256.HashData(data), data);
            }, image =>
            {
                long id = (long?)Scalar(find, image.Hash) ?? (long)Scalar(insert, image.Hash, image.Data)!;
                Run(insertVersion, image.Name, source.Edition, id);
                images++;
            });
        }

        static string[] FilesIn(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];

        /// <summary>Reads and prepares the files on all cores; storing happens here, on the calling thread.</summary>
        void ForEachFile(WdsSource source, BuildPhase phase, string folder, string pattern, Func<string, Prepared> prepare, Action<Prepared> store)
        {
            string[] files = FilesIn(folder, pattern);
            Report(source, phase, 0, files.Length);
            using var queue = new BlockingCollection<Prepared>(256);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var failed = new ConcurrentQueue<(string File, string Message)>();
            var reading = Task.Run(() =>
            {
                try
                {
                    Parallel.ForEach(files, new ParallelOptions { CancellationToken = stop.Token, MaxDegreeOfParallelism = Environment.ProcessorCount }, file =>
                    {
                        try
                        {
                            queue.Add(prepare(file), stop.Token);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                        {
                            failed.Enqueue((Path.GetFileNameWithoutExtension(file), ex.Message));
                        }
                    });
                }
                finally
                {
                    queue.CompleteAdding();
                }
            }, CancellationToken.None);
            try
            {
                int done = 0;
                foreach (var item in queue.GetConsumingEnumerable(cancel))
                {
                    store(item);
                    if (++done % 50 == 0)
                        Report(source, phase, done, files.Length);
                }
                reading.GetAwaiter().GetResult();
            }
            finally
            {
                stop.Cancel();
                try { reading.Wait(CancellationToken.None); } catch (AggregateException) { }
            }
            foreach (var (file, message) in failed)
                AddProblem(source, file, message);
        }

        /// <summary>The search index over the names in the trees: built last, from the merged trees of all editions.</summary>
        void IndexEntries()
        {
            Execute("DELETE FROM entry; INSERT INTO entry_text (entry_text) VALUES ('delete-all');");
            var trees = new List<(string Code, int Edition, WdsNode Root)>();
            using (var select = Command("SELECT code, edition, data FROM tree ORDER BY code, edition DESC"))
            using (var reader = select.ExecuteReader())
            {
                while (reader.Read())
                    trees.Add((reader.GetString(0), reader.GetInt32(1), LibraryFormat.ReadTree(LibraryFormat.Unpack((byte[])reader[2]), reader.GetInt32(1))));
            }
            using var insert = Command("INSERT INTO entry (tree, code, doc, kind, name) VALUES ($tree, $code, $doc, $kind, $name) RETURNING id", "$tree", "$code", "$doc", "$kind", "$name");
            using var insertText = Command("INSERT INTO entry_text (rowid, name) VALUES ($id, $name)", "$id", "$name");
            foreach (var group in trees.GroupBy(t => t.Code))
            {
                cancel.ThrowIfCancellationRequested();
                var tree = group.First().Root;
                foreach (var older in group.Skip(1))
                    tree = TreeMerger.Merge(tree, group.First().Edition, older.Root, older.Edition);
                foreach (var node in tree.Descendants().Where(n => n.IsDocument || n.Code != null).DistinctBy(n => (n.Code, n.DocKey, n.Name)))
                {
                    var id = Scalar(insert, group.Key, node.Code, node.DocKey, (int)node.Kind, node.Name);
                    Run(insertText, id, node.Name);
                }
            }
        }

        void AddProblem(WdsSource source, string file, string message)
        {
            problems.Add(new BuildProblem(source.Edition, file, message));
            using var insert = Command("INSERT INTO problem VALUES ($edition, $file, $message)", "$edition", "$file", "$message");
            Run(insert, source.Edition, file, message);
        }

        /// <summary>The share of each phase in the time an edition takes.</summary>
        static readonly double[] Shares = [0.02, 0.45, 0.2, 0.3, 0.03];

        void Report(WdsSource source, BuildPhase phase, int done, int total)
        {
            double within = Shares.Take((int)phase).Sum() + Shares[(int)phase] * (total == 0 ? 1 : (double)done / total);
            double fraction = phase == BuildPhase.Index ? 0.98 : 0.98 * (current + within) / sources.Count;
            progress?.Report(new BuildProgress(source.Version, phase, done, total, Math.Min(fraction, 1)));
        }

        void Execute(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        SqliteCommand Command(string sql, params string[] parameters)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (string name in parameters)
                command.Parameters.Add(new SqliteParameter { ParameterName = name });
            return command;
        }

        static void Bind(SqliteCommand command, object?[] values)
        {
            for (int i = 0; i < values.Length; i++)
                command.Parameters[i].Value = values[i] ?? DBNull.Value;
        }

        static void Run(SqliteCommand command, params object?[] values)
        {
            Bind(command, values);
            command.ExecuteNonQuery();
        }

        static object? Scalar(SqliteCommand command, params object?[] values)
        {
            Bind(command, values);
            return command.ExecuteScalar();
        }
    }

    /// <summary>UTF-8, or Windows-1252-like Latin 1 where a file is not valid UTF-8.</summary>
    internal static string Decode(byte[] data)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(data);
        }
    }

    [GeneratedRegex(@"\r\n?")]
    private static partial Regex LineEnds();
}
