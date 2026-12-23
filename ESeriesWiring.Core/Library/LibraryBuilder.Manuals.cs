using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Library;

/// <summary>The old PDF manuals that are to be read in, and what can read them.</summary>
public sealed record ManualImport(ManualSource Source, IManualReader Reader);

public static partial class LibraryBuilder
{
    /// <summary>The folder of the manuals in the tree of a car that has other documents too.</summary>
    const string ManualFolder = "Factory manuals (PDF)";

    sealed partial class Job
    {
        sealed record Recognised(IReadOnlyList<ManualPage> Pages, IReadOnlyList<ManualSection> Sections);

        /// <summary>Recognises the text of all pages, divides the books into their sections and stores them with the PDF files.</summary>
        void ReadManuals(ManualImport import)
        {
            Report("PDF", BuildPhase.Models, 0, 1);
            var plan = ManualPlan.Make(import.Source, cancel);
            var years = import.Source.Books.Select(b => b.Year).Concat(import.Source.Discs.SelectMany(d => d.Name == "tech_doc" ? new[] { 1996, 1998 } : [1998, 2000])).ToList();
            if (plan.Files.Count == 0)
                throw new InvalidDataException($"No manuals in {import.Source.Root}");
            StartEdition(LibraryEdition.Manuals, years.Min() == years.Max() ? $"{years.Min()}" : $"{years.Min()}–{years.Max()}", "ETM", "", "us");
            Execute(LibraryFormat.Manuals);
            foreach (var failure in plan.Failures)
                AddProblem(LibraryEdition.Manuals, failure.File, failure.Message);

            var recognised = Recognise(plan, import.Reader);
            var titles = recognised.Values.SelectMany(r => r.Sections.Where(s => s.Number.Length > 0 && s.Title.Length > 0).Select(s => (s.Number, s.Title)).Distinct())
                .GroupBy(s => s.Number).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, int>)g.GroupBy(s => s.Title).ToDictionary(t => t.Key, t => t.Count()));

            // The same chapter in the books of the car for the other years, for one whose own title could not be read
            var perCar = recognised.SelectMany(r => r.Value.Sections.Where(s => s.Number.Length > 0 && s.Title.Length > 0).Select(s => (Key: (CarOf(r.Key), s.Number), s.Title)))
                .GroupBy(s => s.Key).ToDictionary(g => g.Key, g => ManualTitles.MostCommon(g.Select(s => s.Title)));

            // The lines below the titles are printed in grey boxes and are often misread: one that no other page has says nothing
            var below = recognised.Values.SelectMany(r => r.Sections.SelectMany(s => s.PageTitles.Where(t => t.Length > 0).Select(t => (s.Number, Title: t))))
                .GroupBy(t => t.Number).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, int>)g.GroupBy(t => t.Title).ToDictionary(t => t.Key, t => t.Count()));

            StoreFiles(plan.Files.Where(f => recognised.ContainsKey(f.Name)).ToList());
            using var findContent = Command("SELECT id FROM content WHERE hash = $hash", "$hash");
            using var insertContent = Command("INSERT INTO content (hash, title, data) VALUES ($hash, $title, $data) RETURNING id", "$hash", "$title", "$data");
            using var insertText = Command("INSERT INTO content_text (rowid, title, body) VALUES ($id, $title, $body)", "$id", "$title", "$body");
            using var insertVersion = Command("INSERT INTO version VALUES ($doc, $edition, $content, $kind)", "$doc", "$edition", "$content", "$kind");
            using var insertTree = Command("INSERT INTO tree VALUES ($code, $edition, $data)", "$code", "$edition", "$data");
            using var insertModel = Command("INSERT INTO model VALUES ($code, $edition, $position, $tree, $series, $chassis, $from, $to, NULL)",
                "$code", "$edition", "$position", "$tree", "$series", "$chassis", "$from", "$to");
            var stored = new Dictionary<string, DocKind>();
            int position = 0;
            foreach (var model in ManualModels.All.Where(m => plan.Cars.ContainsKey(m.Tree)))
            {
                cancel.ThrowIfCancellationRequested();
                var root = new WdsNode { Name = model.Chassis[0] };
                foreach (var entry in plan.Cars[model.Tree])
                    AddEntry(entry, root, "");
                if (root.Children.Count == 0)
                    continue;
                Run(insertTree, model.Tree, LibraryEdition.Manuals, LibraryFormat.Pack(LibraryFormat.WriteTree(root)));
                Run(insertModel, model.Code, LibraryEdition.Manuals, position++, model.Tree, model.Series, string.Join(' ', model.Chassis), model.From, model.To);
            }

            void AddEntry(ManualEntry entry, WdsNode parent, string path)
            {
                if (entry.File is { } file)
                {
                    if (!recognised.TryGetValue(file.Name, out var read))
                        return;
                    // A scanned book, or one of a CD with numbered bookmarks, becomes a folder with its sections
                    if (file.IsScannedBook || ManualPlan.IsBook(file.Outline))
                        AddSections(entry, file, read, parent);
                    else
                    {
                        string key = ManualSheets.KeyPrefix + file.Name;
                        var kind = Store(key, entry.Name, ManualPlan.KindOf($"{path}/{entry.Name}"), file, 0, ManualPlan.PageTitlesOf(file.Outline, read.Pages.Count), read);
                        parent.Children.Add(new WdsNode { Name = entry.Name, DocKey = key, Kind = kind });
                    }
                    return;
                }
                var folder = new WdsNode { Name = entry.Name };
                foreach (var child in entry.Children)
                    AddEntry(child, folder, $"{path}/{entry.Name}");
                if (folder.Children.Count > 0)
                    parent.Children.Add(folder);
            }

            void AddSections(ManualEntry entry, ManualFile file, Recognised read, WdsNode parent)
            {
                var folder = new WdsNode { Name = entry.Name };
                var keys = new HashSet<string>();
                foreach (var section in read.Sections)
                {
                    string title = section.Title.Length > 0 ? section.Title : perCar.GetValueOrDefault((CarOf(file.Name), section.Number), "");
                    if (file.IsScannedBook)
                        title = ManualTitles.Tidy(section.Number.Length == 0 ? title : ManualTitles.Correct(title, titles.GetValueOrDefault(section.Number) ?? new Dictionary<string, int>()));
                    if (title.Length == 0)
                        title = section.First == 0 ? "Contents" : $"Pages {section.First + 1}–{section.First + section.Count}";
                    // Supplements go through the numbers once more
                    string id = section.Number.Length > 0 ? section.Number : $"p{section.First + 1}", key = $"{ManualSheets.KeyPrefix}{file.Name}#{id}";
                    for (int again = 2; !keys.Add(key); again++)
                        key = $"{ManualSheets.KeyPrefix}{file.Name}#{id}-{again}";
                    string name = $"{section.Number} {title}".Trim();
                    var kind = Store(key, name, ManualPlan.KindOf(title), file, section.First, section.PageTitles.Select(t => PageTitle(section.Number, t)).ToList(), read);
                    folder.Children.Add(new WdsNode { Name = name, DocKey = key, Kind = kind });
                }
                if (folder.Children.Count > 0)
                    parent.Children.Add(folder);
            }

            // "e32_91" → "e32"
            static string CarOf(string file) => file.Split('_')[0];

            string PageTitle(string number, string read)
            {
                if (read.Length == 0 || !below.TryGetValue(number, out var votes))
                    return "";
                string title = ManualTitles.Correct(read, votes);
                return votes.GetValueOrDefault(title) > 1 ? ManualTitles.Tidy(title) : "";
            }

            DocKind Store(string key, string title, DocKind kind, ManualFile file, int first, IReadOnlyList<string> pageTitles, Recognised read)
            {
                // The same document can be listed for several cars and years
                if (stored.TryGetValue(key, out var known))
                    return known;
                stored[key] = kind;
                var sheets = new ManualSheets(file.Name, pageTitles.Select((t, i) => new ManualSheet(first + i, OneLine(t), read.Pages[first + i].Height, read.Pages[first + i].Lines)).ToList());
                string text = sheets.Write();
                byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
                long? id = (long?)Scalar(findContent, hash);
                if (id == null)
                {
                    id = (long)Scalar(insertContent, hash, title, LibraryFormat.Pack(text))!;
                    Run(insertText, id, title, string.Join('\n', sheets.Pages.SelectMany(p => p.Lines.Select(l => l.Text).Prepend(p.Title))));
                }
                Run(insertVersion, key, LibraryEdition.Manuals, id, (int)kind);
                documents++;
                return kind;
            }
        }

        static string OneLine(string text) => text.Replace('\t', ' ').Replace('\n', ' ');

        /// <summary>The long part, on all cores.</summary>
        Dictionary<string, Recognised> Recognise(ManualPlan plan, IManualReader reader)
        {
            var result = new ConcurrentDictionary<string, Recognised>();
            var failed = new ConcurrentQueue<(string File, string Message)>();
            // The size tells how many pages there are, well enough to show how far it is and to begin with the largest
            var files = plan.Files.Select(f => (File: f, Size: new FileInfo(f.Path) is { Exists: true } info ? info.Length : 0)).OrderByDescending(f => f.Size).ToList();
            double all = Math.Max(1, files.Sum(f => f.Size));
            int pages = 0;
            var gate = new Lock();
            double done = 0;
            Report("PDF", BuildPhase.Pages, 0, 1);
            Parallel.ForEach(Partitioner.Create(files, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount }, item =>
            {
                try
                {
                    using var manual = reader.Open(item.File.Path);
                    var read = new List<ManualPage>(manual.PageCount);
                    for (int i = 0; i < manual.PageCount; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        try
                        {
                            read.Add(Clean(manual.Read(i)));
                        }
                        catch (InvalidDataException ex)
                        {
                            failed.Enqueue(($"{item.File.Name}, {i + 1}", ex.Message));
                            read.Add(new ManualPage(ManualPage.Width, [], []));
                        }
                        lock (gate)
                        {
                            done += item.Size / all / manual.PageCount;
                            if (++pages % 20 == 0)
                                Report("PDF", BuildPhase.Pages, pages, 0, done);
                        }
                    }
                    if (read.Count > 0)
                        result[item.File.Name] = new Recognised(read, ManualPlan.IsBook(item.File.Outline) ? ManualPlan.SectionsOf(item.File.Outline, read.Count) : item.File.IsScannedBook ? ManualSections.Find(read) : []);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    failed.Enqueue((item.File.Name, ex.Message));
                }
            });
            foreach (var (file, message) in failed)
                AddProblem(LibraryEdition.Manuals, file, message);
            if (result.IsEmpty)
                throw new InvalidDataException(failed.TryPeek(out var first) ? first.Message : "no pages");
            return new Dictionary<string, Recognised>(result);
        }

        /// <summary>Lines and tabs separate the stored texts.</summary>
        static ManualPage Clean(ManualPage page) => page with { Lines = page.Lines.Select(l => l with { Text = ManualTitles.Codes(OneLine(l.Text)) }).Where(l => l.Text.Length > 0).ToList() };

        void StoreFiles(IReadOnlyList<ManualFile> files)
        {
            using var insert = Command("INSERT INTO manual (name, data) VALUES ($name, $data)", "$name", "$data");
            for (int i = 0; i < files.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                Report("PDF", BuildPhase.Storing, i, files.Count);
                Run(insert, files[i].Name, File.ReadAllBytes(files[i].Path));
            }
        }
    }
}
