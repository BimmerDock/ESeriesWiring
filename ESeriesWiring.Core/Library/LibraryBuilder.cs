using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BimmerDock.Ista;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Ista;
using ESeriesWiring.Core.Wds;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Library;

public enum BuildPhase
{
    Models,
    Diagrams,
    Documents,
    Images,
    Films,
    /// <summary>The pages of the PDF manuals are recognised.</summary>
    Pages,
    /// <summary>The PDF files are copied into the library.</summary>
    Storing,
    Index,
}

/// <param name="Version">What is being read: "WDS v15.0".</param>
/// <param name="Fraction">0…1 over the whole job.</param>
public sealed record BuildProgress(string Version, BuildPhase Phase, int Done, int Total, double Fraction);

/// <summary>A file of the original that is damaged or missing; it never stops the import.</summary>
public sealed record BuildProblem(int Edition, string File, string Message);

public sealed record BuildResult(int Documents, int Images, IReadOnlyList<BuildProblem> Problems, TimeSpan Duration);

/// <summary>
/// Reads WDS editions, ISTA and the old PDF manuals into a library file. Works on a temporary file next to the target, which only replaces the target
/// when everything is done: a cancelled or failed import leaves the old library as it was. The folders of the originals are only read.
/// </summary>
public static partial class LibraryBuilder
{
    const string TemporarySuffix = ".building";

    /// <param name="keep">Add to the existing library instead of replacing it; an edition it already has is read again.</param>
    public static BuildResult Build(string target, IReadOnlyList<WdsSource> sources, IstaSource? ista, bool keep, IProgress<BuildProgress>? progress, CancellationToken cancel, ManualImport? manuals = null)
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
                result = new Job(connection, sources, ista, manuals, progress, cancel).Run(create: !keep);
            // Reading in takes minutes, and the user may have written a note meanwhile
            MarkStore.Merge(temporary, MarkStore.TryRead(target));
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
        bool added = new Job(connection, [source], null, null, null, CancellationToken.None).ReadLegend(source);
        transaction.Commit();
        return added;
    }

    sealed record Prepared(string Name, byte[] Hash, byte[] Data, string Title = "", string Body = "", DocKind Kind = DocKind.Other, string[]? Codes = null, string? Problem = null);

    sealed partial class Job(SqliteConnection connection, IReadOnlyList<WdsSource> sources, IstaSource? ista, ManualImport? manuals, IProgress<BuildProgress>? progress, CancellationToken cancel)
    {
        readonly List<BuildProblem> problems = [];
        int documents, images, current;

        public BuildResult Run(bool create)
        {
            Execute("PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF; PRAGMA temp_store = MEMORY; PRAGMA cache_size = -200000;");
            if (create)
                Execute($"PRAGMA page_size = 8192; PRAGMA application_id = {LibraryFormat.ApplicationId}; PRAGMA user_version = {LibraryFormat.VersionWithoutManuals};" + LibraryFormat.Schema + LibraryFormat.Added);
            else if ((long)Scalar(Command("PRAGMA user_version"))! < 2)
                Execute($"PRAGMA user_version = {LibraryFormat.VersionWithoutManuals};" + LibraryFormat.Added);
            using var transaction = connection.BeginTransaction();
            foreach (var source in sources)
            {
                ReadEdition(source);
                current++;
            }
            if (ista != null)
            {
                ReadIsta(ista);
                current++;
            }
            if (manuals != null)
            {
                ReadManuals(manuals);
                current++;
            }
            Report("", BuildPhase.Index, 0, 1);
            IndexEntries();
            RemoveOrphans();
            transaction.Commit();
            Execute("PRAGMA optimize;");
            return new BuildResult(documents, images, problems, TimeSpan.Zero);
        }

        static string NameOf(WdsSource source) => $"WDS v{source.Version}";

        static string NameOf(IstaSource source) => $"ISTA {source.Version}";

        /// <summary>Makes room for an edition; what an earlier import of it has left is removed.</summary>
        void StartEdition(int edition, string version, string disc, string date, string language)
        {
            foreach (string table in new[] { "edition", "model", "tree", "version", "image_version", "problem" })
                Execute($"DELETE FROM {table} WHERE {(table == "edition" ? "id" : "edition")} = {edition}");
            using var insert = Command("INSERT INTO edition VALUES ($id, $version, $disc, $date, $language, $imported)", "$id", "$version", "$disc", "$date", "$language", "$imported");
            Run(insert, edition, version, disc, date, language, DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Contents and pictures that belonged to an import that has been replaced. The text index cannot forget a row, so
        /// the rows stay, empty and under a hash that nothing has.
        /// </summary>
        void RemoveOrphans() => Execute("""
            UPDATE content SET hash = randomblob(32), title = '', data = x'' WHERE length(data) > 0 AND id NOT IN (SELECT content FROM version);
            DELETE FROM mention WHERE content NOT IN (SELECT content FROM version);
            DELETE FROM image WHERE id NOT IN (SELECT image FROM image_version);
            """);

        void ReadEdition(WdsSource source)
        {
            Report(NameOf(source), BuildPhase.Models, 0, 1);
            StartEdition(source.Edition, source.Version, source.Disc, source.Date, source.Language);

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
                AddProblem(source.Edition, $"{link.Folder} ({link.DocKey})", "missing");

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReadDocuments(source.Edition, NameOf(source), BuildPhase.Diagrams, FilesIn(diagrams, "*.svgz"), f => PrepareDiagram(f, kinds), FileName, found);
            ReadDocuments(source.Edition, NameOf(source), BuildPhase.Documents, FilesIn(pages, "*.htm"), f => PreparePage(f, kinds), FileName, found);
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

        static string FileName(string file) => Path.GetFileNameWithoutExtension(file);

        void ReadDocuments<T>(int edition, string name, BuildPhase phase, IReadOnlyList<T> sources, Func<T, Prepared> prepare, Func<T, string> nameOf, HashSet<string> found)
        {
            using var findContent = Command("SELECT id FROM content WHERE hash = $hash", "$hash");
            using var insertContent = Command("INSERT INTO content (hash, title, data) VALUES ($hash, $title, $data) RETURNING id", "$hash", "$title", "$data");
            using var insertText = Command("INSERT INTO content_text (rowid, title, body) VALUES ($id, $title, $body)", "$id", "$title", "$body");
            using var insertMention = Command("INSERT INTO mention VALUES ($code, $content)", "$code", "$content");
            using var insertVersion = Command("INSERT INTO version VALUES ($doc, $edition, $content, $kind)", "$doc", "$edition", "$content", "$kind");
            ForEach(edition, name, phase, sources, prepare, nameOf, doc =>
            {
                if (doc.Problem != null)
                    AddProblem(edition, doc.Name, doc.Problem);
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
                Run(insertVersion, doc.Name, edition, id, (int)doc.Kind);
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
            return PrepareDiagram(name, Decode(raw), SHA256.HashData(raw), kinds.GetValueOrDefault(name, DocKind.Diagram));
        }

        static Prepared PrepareDiagram(string name, string svg, byte[] hash, DocKind kind)
        {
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
            return new Prepared(name, hash, LibraryFormat.Pack(svg), title, body, kind, SvgDiagramReader.FindCodes(svg).ToArray(), problem);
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

        void ReadImages(WdsSource source) => ReadImages(source.Edition, NameOf(source), FilesIn(source.ImageFolder, "*.png"), file =>
        {
            byte[] data = File.ReadAllBytes(file);
            return new Prepared(Path.GetFileNameWithoutExtension(file), SHA256.HashData(data), data);
        }, FileName);

        void ReadImages<T>(int edition, string name, IReadOnlyList<T> sources, Func<T, Prepared> prepare, Func<T, string> nameOf)
        {
            using var find = Command("SELECT id FROM image WHERE hash = $hash", "$hash");
            using var insert = Command("INSERT INTO image (hash, data) VALUES ($hash, $data) RETURNING id", "$hash", "$data");
            using var insertVersion = Command("INSERT OR IGNORE INTO image_version VALUES ($name, $edition, $image)", "$name", "$edition", "$image");
            ForEach(edition, name, BuildPhase.Images, sources, prepare, nameOf, image =>
            {
                long id = (long?)Scalar(find, image.Hash) ?? (long)Scalar(insert, image.Hash, image.Data)!;
                Run(insertVersion, image.Name, edition, id);
                images++;
            });
        }

        static string[] FilesIn(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];

        /// <summary>Reads and prepares the sources (files) on all cores; storing happens here, on the calling thread.</summary>
        void ForEach<T>(int edition, string name, BuildPhase phase, IReadOnlyList<T> sources, Func<T, Prepared> prepare, Func<T, string> nameOf, Action<Prepared> store)
        {
            Report(name, phase, 0, sources.Count);
            using var queue = new BlockingCollection<Prepared>(256);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var failed = new ConcurrentQueue<(string File, string Message)>();
            var reading = Task.Run(() =>
            {
                try
                {
                    Parallel.ForEach(sources, new ParallelOptions { CancellationToken = stop.Token, MaxDegreeOfParallelism = Environment.ProcessorCount }, source =>
                    {
                        try
                        {
                            queue.Add(prepare(source), stop.Token);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                        {
                            failed.Enqueue((nameOf(source), ex.Message));
                        }
                    });
                }
                catch (AggregateException ex)
                {
                    // One fault is enough to say, and the caller knows what to do with it
                    ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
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
                        Report(name, phase, done, sources.Count);
                }
                reading.GetAwaiter().GetResult();
            }
            finally
            {
                stop.Cancel();
                try { reading.Wait(CancellationToken.None); } catch (AggregateException) { }
            }
            foreach (var (file, message) in failed)
                AddProblem(edition, file, message);
        }

        /// <summary>The search index over the names in the trees: built last, from the merged trees of all editions.</summary>
        void IndexEntries()
        {
            Execute("DELETE FROM entry; INSERT INTO entry_text (entry_text) VALUES ('delete-all');");
            Execute($"DELETE FROM tree WHERE edition = {LibraryFormat.Joint}");
            var fits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using (var select = Command("SELECT doc, fit FROM document_fit"))
            using (var reader = select.ExecuteReader())
            {
                while (reader.Read())
                    fits[reader.GetString(0)] = reader.GetInt32(1);
            }
            var trees = new List<(string Code, int Edition, WdsNode Root)>();
            using (var select = Command("SELECT code, edition, data FROM tree ORDER BY code, edition DESC"))
            using (var reader = select.ExecuteReader())
            {
                while (reader.Read())
                    trees.Add((reader.GetString(0), reader.GetInt32(1), LibraryFormat.ReadTree(LibraryFormat.Unpack((byte[])reader[2]), reader.GetInt32(1))));
            }
            using var insert = Command("INSERT INTO entry (tree, code, doc, kind, name, fit) VALUES ($tree, $code, $doc, $kind, $name, $fit) RETURNING id", "$tree", "$code", "$doc", "$kind", "$name", "$fit");
            using var insertTree = Command("INSERT INTO tree VALUES ($code, $edition, $data)", "$code", "$edition", "$data");
            using var insertText = Command("INSERT INTO entry_text (rowid, name) VALUES ($id, $name)", "$id", "$name");
            foreach (var group in trees.GroupBy(t => t.Code))
            {
                cancel.ThrowIfCancellationRequested();
                var wds = group.Where(t => t.Edition is not (LibraryEdition.Ista or LibraryEdition.Manuals)).ToList();
                var fromIsta = group.FirstOrDefault(t => t.Edition == LibraryEdition.Ista).Root;
                var fromManuals = group.FirstOrDefault(t => t.Edition == LibraryEdition.Manuals).Root;
                var tree = wds.Count > 0 ? wds[0].Root : fromIsta ?? fromManuals!;
                foreach (var older in wds.Skip(1))
                    tree = TreeMerger.Merge(tree, wds[0].Edition, older.Root, older.Edition);
                bool isJoint = wds.Count > 0 && fromIsta != null || tree != fromManuals && fromManuals != null;
                if (wds.Count > 0 && fromIsta != null)
                    tree = IstaMerger.Merge(tree, fromIsta, key => fits.GetValueOrDefault(key));
                if (tree != fromManuals && fromManuals != null)
                {
                    var folder = new WdsNode { Name = ManualFolder, Edition = LibraryEdition.Manuals };
                    folder.Children.AddRange(fromManuals.Children);
                    tree.Children.Add(folder);
                }
                if (isJoint)
                {
                    Run(insertTree, group.Key, LibraryFormat.Joint, LibraryFormat.Pack(LibraryFormat.WriteTree(tree)));
                }
                foreach (var node in tree.Descendants().Where(n => n.IsDocument || n.Code != null).DistinctBy(n => (n.Code, n.DocKey, n.Name)))
                {
                    var id = Scalar(insert, group.Key, node.Code, node.DocKey, (int)node.Kind, node.Name, node.Fit);
                    Run(insertText, id, node.Name);
                }
            }
        }

        void AddProblem(int edition, string file, string message)
        {
            problems.Add(new BuildProblem(edition, file, message));
            using var insert = Command("INSERT INTO problem VALUES ($edition, $file, $message)", "$edition", "$file", "$message");
            Run(insert, edition, file, message);
        }

        /// <summary>The share of each phase in the time an edition takes.</summary>
        static readonly double[] Shares = [0.02, 0.46, 0.21, 0.31, 0, 0, 0, 0], IstaShares = [0.25, 0.35, 0.15, 0.2, 0.05, 0, 0, 0], ManualShares = [0.02, 0, 0, 0, 0, 0.93, 0.05, 0];

        void Report(string name, BuildPhase phase, int done, int total) => Report(name, phase, done, total, total == 0 ? 1 : (double)done / total);

        void Report(string name, BuildPhase phase, int done, int total, double share)
        {
            double[] shares = current < sources.Count ? Shares : current == sources.Count && ista != null ? IstaShares : ManualShares;
            double within = shares.Take((int)phase).Sum() + shares[(int)phase] * share;
            double fraction = phase == BuildPhase.Index ? 0.97 : 0.97 * (current + within) / (sources.Count + (ista == null ? 0 : 1) + (manuals == null ? 0 : 1));
            progress?.Report(new BuildProgress(name, phase, done, total, Math.Min(fraction, 1)));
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
