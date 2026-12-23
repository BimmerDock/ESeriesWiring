using System.Text;
using BimmerDock.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.Core.Wds;
using PdfSharp.Pdf;

namespace ESeriesWiring.Tests;

/// <summary>PDF manuals with made-up pages: what "recognition" sees on them is said by the test.</summary>
public sealed class ManualTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "ESeriesWiring.Tests." + Guid.NewGuid().ToString("N"));
    readonly FakeReader reader = new();

    string LibraryPath => Path.Combine(folder, "out", "test.wdslib");

    public void Dispose()
    {
        WiringLibrary.ReleaseFiles();
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    sealed class FakeReader : IManualReader
    {
        public Dictionary<string, IReadOnlyList<ManualPage>> Files { get; } = [];

        public IManual Open(string path) => Files.TryGetValue(Path.GetFileNameWithoutExtension(path), out var pages) ? new Fake(pages) : throw new InvalidDataException("damaged");

        sealed class Fake(IReadOnlyList<ManualPage> pages) : IManual
        {
            public int PageCount => pages.Count;

            public ManualPage Read(int page) => pages[page];

            public void Dispose()
            {
            }
        }
    }

    static ManualLine Line(string text, int x = 100, int y = 40, int height = 22) => new(text, x, y, 300, height);

    /// <summary>A page as in the books until about 1986: the number of the page and the title.</summary>
    static ManualPage Old(string title, params string[] texts) => new(1240, [Line(title), .. texts.Select((t, i) => Line(t, 200, 300 + 40 * i, 12))], []);

    /// <summary>As in those with the number of the section above the page.</summary>
    static ManualPage Middle(string number, string title, string below = "") =>
        new(1240, [Line(number, 100, 40), Line(title, 500, 42), .. below.Length > 0 ? new[] { Line(below, 500, 92) } : []], []);

    /// <summary>As in the later ones, with the number at the edge.</summary>
    static ManualPage New(string number, string? title, params string[] texts) =>
        new(1240, [.. title == null ? [] : new[] { Line("BMW", 60, 130), Line(title, 180, 130) }, .. texts.Select((t, i) => Line(t, 200, 300 + 40 * i, 12))], number.Length == 0 ? [] : [number]);

    string Pdf(string relative, int pages, Action<PdfDocument>? change = null)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var document = new PdfDocument();
        for (int i = 0; i < pages; i++)
            document.AddPage();
        change?.Invoke(document);
        document.Save(path);
        return path;
    }

    string Book(string name, params ManualPage[] pages)
    {
        reader.Files[name] = pages;
        return Pdf(Path.Combine("books", name + ".pdf"), pages.Length);
    }

    WiringLibrary Build(bool keep = false)
    {
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(LibraryPath, [], null, keep, null, CancellationToken.None, new ManualImport(ManualSource.Find(folder), reader));
        return WiringLibrary.Open(LibraryPath);
    }

    static WdsNode At(WdsNode root, params string[] path) => path.Aggregate(root, (node, name) => node.Children.Single(c => c.Name == name));

    // ---- The sections of a book ----------------------------------------------------------------------------------

    [Fact]
    public void Old_books_are_divided_by_their_titles()
    {
        var sections = ManualSections.Find([new ManualPage(1240, [], []), Old("10 START"), Old("START 11"), Old("12 HORN/LIGHTER"), Old("HORN/L1GHTER 13"), Old("14 WINDOWS")]);
        Assert.Equal(["", "START", "HORN/LIGHTER", "WINDOWS"], sections.Select(s => s.Title));
        Assert.Equal([(0, 1), (1, 2), (3, 2), (5, 1)], sections.Select(s => (s.First, s.Count)));
    }

    [Fact]
    public void The_number_above_the_page_divides_the_later_books()
    {
        var sections = ManualSections.Find([Middle("0670-0", "POWER DISTRIBUTION"), Middle("0670-1", "POWER DISTRIBUTION", "FUSE DETAILS: FUSE 3"), new ManualPage(1240, [], []), Middle("1240-0", "START"), Middle("5126A-0", "LOCKS"), Middle("5126A-1", "LOCKS")]);
        Assert.Equal(["0670", "1240", "5126A"], sections.Select(s => s.Number));
        Assert.Equal([3, 1, 2], sections.Select(s => s.Count));
        Assert.Equal(["", "FUSE DETAILS: FUSE 3", ""], sections[0].PageTitles);
    }

    [Fact]
    public void The_number_at_the_edge_divides_the_last_ones()
    {
        // The second is misread, the fifth not read at all
        var sections = ManualSections.Find([New("2/89 0670.2-00", "POWER DISTRIBUTION"), New("2/89 0610.2-01", null), New("2/89 O67O.2-02", null), New("2/89 1240.0-00", "START"), New("", null), New("2/89 1290.0-00", "BOX FAN")]);
        Assert.Equal([("0670.2", "POWER DISTRIBUTION", 3), ("1240.0", "START", 2), ("1290.0", "BOX FAN", 1)], sections.Select(s => (s.Number, s.Title, s.Count)));
    }

    [Theory]
    [InlineData("HEATING AND AIR CONDITIONING", "Heating and Air Conditioning")]
    [InlineData("INJECTION (DME 1.3)", "Injection (DME 1.3)")]
    [InlineData("CENTRAL BODY ELECTRONICS (ZKE)", "Central Body Electronics (ZKE)")]
    [InlineData("ABS/ASC", "ABS/ASC")]
    [InlineData("Already in small letters", "Already in small letters")]
    public void Titles_in_capitals_become_readable(string printed, string shown) => Assert.Equal(shown, ManualTitles.Tidy(printed));

    [Fact]
    public void Misread_titles_are_corrected_by_the_other_books()
    {
        var votes = new Dictionary<string, int> { ["PARK/TAIL LIGHTS"] = 5, ["PARK/TAU LIGHTS"] = 1 };
        Assert.Equal("PARK/TAIL LIGHTS", ManualTitles.Correct("PARK/TAU LIGHTS", votes));
        Assert.Equal("PARK/TAIL LIGHTS", ManualTitles.Correct("", votes));
        Assert.Equal("SOMETHING ELSE", ManualTitles.Correct("SOMETHING ELSE", votes));
        // Not a mistake: two different fuses
        Assert.False(ManualTitles.IsSimilar("FUSE 21", "FUSE 27"));
    }

    [Fact]
    public void Pages_survive_being_stored()
    {
        var sheets = new ManualSheets("e30_88", [new ManualSheet(4, "Fuse 3", 1240, [Line("PUMP 15A")]), new ManualSheet(5, "", 1100, [])]);
        var read = ManualSheets.Read(sheets.Write());
        Assert.Equal("e30_88", read.Manual);
        Assert.Equal([(4, "Fuse 3", 1240, 1), (5, "", 1100, 0)], read.Pages.Select(p => (p.Page, p.Title, p.Height, p.Lines.Count)));
        Assert.Equal(Line("PUMP 15A"), read.Pages[0].Lines[0]);
        Assert.Throws<InvalidDataException>(() => ManualSheets.Read("e30_88\n#x\t1\t\n"));
    }

    [Fact]
    public void Edge_numbers_without_a_part_divide_a_book_too()
    {
        var sections = ManualSections.Find([New("", null), New("0661- oo", "FUSE CHARTS"), New("0671-02", "FUSE DETAILS"), New("0671.1-03", "FUSE DETAILS"), New("08/87", null), New("1367a-a", "IGNITION"), New("1367a-b", "IGNITION")]);
        Assert.Equal(["", "0661", "0671", "1367a"], sections.Select(s => s.Number));
        Assert.Equal([1, 1, 3, 2], sections.Select(s => s.Count));
        Assert.Equal("FUSE DETAILS", sections[2].Title);
    }

    [Fact]
    public void Section_without_a_title_gets_that_of_the_same_car()
    {
        Book("e32_87", New("0671-01", "FUSE DETAILS"));
        Book("e34_89", New("0671.0-01", "GROUND"));
        Book("e32_88", New("0671-01", null, "FUSE 7"));
        var library = Build();
        var years = library.GetTree(library.Models.Single(m => m.Code == "e32").TreeCode, null).Children;
        Assert.Equal(["0671 Fuse Details", "0671 Fuse Details"], years.Select(y => y.Children.Single().Name));
    }

    [Theory]
    [InlineData("INJECTION ELECTRONICS 2.5I ENGINE", "Injection Electronics 2.5i Engine")]
    [InlineData("A/C TEMPERATURE CONTROL 635CSI", "A/C Temperature Control 635CSi")]
    [InlineData("INJECTION ELECTRONICS (DME MI .3) 750IL", "Injection Electronics (DME M1.3) 750iL")]
    public void Models_are_written_as_BMW_does(string read, string expected) => Assert.Equal(expected, ManualTitles.Tidy(read));

    [Theory]
    [InlineData("KIO", "K10")]
    [InlineData("Cloo,C114, AND", "C100,C114, AND")]
    [InlineData("SI17", "S117")]
    [InlineData("Kill the Flood Sill", "Kill the Flood Sill")]
    [InlineData("SOLID STATE FUEL COIL FILL", "SOLID STATE FUEL COIL FILL")]
    public void Digits_of_codes_are_no_letters(string read, string expected) => Assert.Equal(expected, ManualTitles.Codes(read));

    [Fact]
    public void Words_below_each_other_are_found_together()
    {
        var page = new ManualSheet(0, "", 1240, [Line("FUEL", 100, 100, 12), Line("PUMP", 100, 115, 12), Line("RELAY", 100, 130, 12), Line("FUEL TANK", 100, 600, 12), Line("PUMP", 900, 615, 12)]);
        var sheets = new ManualSheets("x", [new ManualSheet(3, "", 1240, [Line("Fuel pump relay K1", 50, 700, 12)]), page]);
        Assert.Equal([(0, 1), (1, 3)], sheets.Find("fuel pump relay").Select(h => (h.Page, h.Lines.Count)));
        Assert.Equal(3, sheets.Find("fuel").Count);
        // Nowhere together: each word
        Assert.Equal(2, sheets.Find("relay socket").Count);
        Assert.Empty(sheets.Find(" "));
        // The connector itself before those whose code only begins like it
        Assert.Equal(["X18 (A4)"], new ManualSheets("x", [new ManualSheet(0, "", 1240, [Line("X18165"), Line("X18 (A4)")])]).Find("x18").Select(h => h.Lines[0].Text));
    }

    // ---- The library ---------------------------------------------------------------------------------------------

    [Fact]
    public void Finds_books_by_their_names()
    {
        foreach (string name in new[] { "e30co_88", "E34_90", "e36ti_98", "e36z3_97", "e99_88", "toc_cd1", "holiday" })
            Pdf(name + ".pdf", 1);
        var books = ManualSource.Find(folder).Books;
        Assert.Equal([("e30", 1988, "Convertible"), ("e34", 1990, ""), ("e36_5", 1998, ""), ("e36_7", 1997, "")], books.Select(b => (b.Car, b.Year, b.Variant)));
    }

    [Fact]
    public void A_book_becomes_a_year_with_its_chapters()
    {
        Book("e30_88", Middle("0670-0", "POWER DISTRIBUTION"), Middle("0670-1", "POWER DISTRIBUTION"), Middle("1240-0", "START"));
        Book("e30co_89", Middle("0670-0", "POWER DISTR1BUTION"), Middle("1240-0", "START"));
        Book("e30m3_89", Middle("0670-0", "POWER DISTRIBUTION"), Middle("1240-0", "START"));
        var library = Build();
        Assert.Equal([LibraryEdition.Manuals], library.Editions.Select(e => e.Id));
        Assert.Equal("1988–1989", library.Editions[0].Version);
        var model = library.Models.Single();
        Assert.Equal(("3", "E30"), (model.Series, model.Chassis.Single()));

        var tree = library.GetTree(model.TreeCode, null);
        Assert.Equal(["1988", "1989 Convertible", "1989 M3"], tree.Children.Select(c => c.Name));
        Assert.Equal(["0670 Power Distribution", "1240 Start"], At(tree, "1989 Convertible").Children.Select(c => c.Name));

        var node = At(tree, "1988", "0670 Power Distribution");
        var sheets = library.ReadSheets(library.GetVersions(node.DocKey!).Single());
        Assert.Equal([0, 1], sheets.Pages.Select(p => p.Page));
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "books", "e30_88.pdf")), library.ReadManual(sheets.Manual));
        Assert.Null(library.ReadManual("e30_99"));
    }

    [Fact]
    public void What_is_written_on_the_pages_is_found()
    {
        Book("e30_84", Old("10 START", "STARTER MOTOR", "SPLICE S117"), Old("11 HORN", "HORN RELAY"));
        var library = Build();
        var car = new CarCatalog(library, library.Models.Single(), null);
        Assert.Contains(car.Search("splice", new VehicleFilter()), h => h.Node.Name == "Start");
        Assert.DoesNotContain(car.Search("splice", new VehicleFilter()), h => h.Node.Name == "Horn");
    }

    [Fact]
    public void Supplements_repeat_numbers_and_stay_apart()
    {
        Book("e30m3_91", Middle("0670-0", "POWER"), Middle("1240-0", "START"), Middle("0670-5", "POWER"));
        var library = Build();
        var year = library.GetTree("e30", null).Children.Single();
        Assert.Equal(3, year.Children.Select(c => c.DocKey).Distinct().Count());
        Assert.Equal([0, 1, 2], year.Children.Select(c => library.ReadSheets(library.GetVersions(c.DocKey!).Single()).Pages[0].Page));
    }

    [Fact]
    public void A_damaged_file_is_noted_and_the_others_are_read()
    {
        Book("e30_88", Middle("1240-0", "START"));
        Pdf("e34_90.pdf", 1);
        var library = Build();
        Assert.Equal(["E30"], library.Models.SelectMany(m => m.Chassis));
        Assert.Contains(library.Problems(), p => p.File == "e34_90");
    }

    [Fact]
    public void Reading_in_again_replaces_the_manuals()
    {
        string old = Book("e30_88", Middle("1240-0", "START"));
        Build();
        File.Delete(old);
        Book("e34_90", New("0670.2-00", "POWER"));
        var library = Build(keep: true);
        Assert.Equal(["E34"], library.Models.SelectMany(m => m.Chassis));
        Assert.Null(library.ReadManual("e30_88"));
        Assert.NotNull(library.ReadManual("e34_90"));
    }

    [Fact]
    public void Older_apps_can_still_read_a_library_without_manuals()
    {
        using var wds = new MadeUpWds();
        wds.Build();
        using (var connection = LibraryFormat.Open(wds.LibraryFile, Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly))
            Assert.Equal(LibraryFormat.VersionWithoutManuals, VersionOf(connection));
        Book("e30_88", Middle("1240-0", "START"));
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(wds.LibraryFile, [], null, keep: true, null, CancellationToken.None, new ManualImport(ManualSource.Find(folder), reader));
        using (var connection = LibraryFormat.Open(wds.LibraryFile, Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly))
            Assert.Equal(LibraryFormat.Version, VersionOf(connection));

        static int VersionOf(Microsoft.Data.Sqlite.SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            return Convert.ToInt32(command.ExecuteScalar());
        }
    }

    // ---- The CDs -------------------------------------------------------------------------------------------------

    /// <summary>A bookmark that opens another file, as the contents of the CDs have them.</summary>
    static PdfDictionary Entry(PdfDocument document, string title, string? file, params PdfDictionary[] children)
    {
        var entry = new PdfDictionary(document);
        document.Internals.AddObject(entry);
        entry.Elements.SetString("/Title", title);
        if (file != null)
        {
            var action = new PdfDictionary(document);
            action.Elements.SetName("/S", "/GoToR");
            action.Elements.SetString("/F", file);
            entry.Elements["/A"] = action;
        }
        Link(entry, children);
        return entry;
    }

    static void Link(PdfDictionary parent, PdfDictionary[] children)
    {
        if (children.Length == 0)
            return;
        parent.Elements.SetReference("/First", children[0]);
        parent.Elements.SetReference("/Last", children[^1]);
        for (int i = 1; i < children.Length; i++)
            children[i - 1].Elements.SetReference("/Next", children[i]);
    }

    void Disc(Func<PdfDocument, PdfDictionary[]> contents) => Pdf(Path.Combine("cd", "startcd.pdf"), 1, d =>
    {
        var root = new PdfDictionary(d);
        d.Internals.AddObject(root);
        Link(root, contents(d));
        d.Internals.Catalog.Elements.SetReference("/Outlines", root);
    });

    void DiscFile(string relative, params (string Title, int Page)[] bookmarks)
    {
        reader.Files[Path.GetFileNameWithoutExtension(relative)] = Enumerable.Range(0, 3).Select(i => New("", null, $"{Path.GetFileNameWithoutExtension(relative)} TEXT {i}")).ToList();
        Pdf(Path.Combine("cd", relative.Replace('/', Path.DirectorySeparatorChar)), 3, d =>
        {
            foreach (var (title, page) in bookmarks)
                d.Outlines.Add(title, d.Pages[page]);
        });
    }

    [Fact]
    public void A_cd_is_sorted_by_its_contents_without_the_repair_part()
    {
        DiscFile("data/e39/my1998/dme.pdf", ("Fuel pump", 1));
        DiscFile("data/e39/repinstr/engine.pdf");
        DiscFile("data/e38/my1998/dme38.pdf");
        Disc(d =>
        [
            Entry(d, "BMW Series 5", null, Entry(d, "1998", null, Entry(d, "Engine control", "data/e39/my1998/dme.pdf")), Entry(d, "1999", null, Entry(d, "Engine control", "data/e39/my1998/dme.pdf")),
                Entry(d, "Repair", null, Entry(d, "Engine", "data/e39/repinstr/engine.pdf"))),
            Entry(d, "BMW Series 7", null, Entry(d, "Engine control", "data/e38/my1998/dme38.pdf"), Entry(d, "Gone", "data/e38/my1998/gone.pdf")),
        ]);
        var library = Build();
        Assert.Equal(["E39", "E38"], library.Models.OrderBy(m => m.Series).Select(m => m.Chassis[0]));
        var disc = library.GetTree(library.Models.Single(m => m.Chassis.Contains("E39")).TreeCode, null).Children.Single();
        Assert.Equal(["1998, 1999"], disc.Children.Select(c => c.Name));
        var document = disc.Children[0].Children.Single();
        Assert.Equal(["", "Fuel pump", ""], library.ReadSheets(library.GetVersions(document.DocKey!).Single()).Pages.Select(p => p.Title));
        // Without bookmarks it is one document as well, not a book
        Assert.Equal(("Engine control", true), library.GetTree(library.Models.Single(m => m.Chassis.Contains("E38")).TreeCode, null).Children.Single().Children.Select(c => (c.Name, c.IsDocument)).Single());
        Assert.Contains(library.Problems(), p => p.File.EndsWith("gone") && p.Message == "missing");
    }

    [Fact]
    public void A_book_on_a_cd_is_divided_by_its_bookmarks()
    {
        reader.Files["e36_98"] = Enumerable.Range(0, 7).Select(i => New("", null)).ToList();
        Pdf(Path.Combine("cd", "data", "e36", "e36_98.pdf"), 7, d =>
        {
            for (int i = 0; i < 6; i++)
                d.Outlines.Add($"0{i}70.0 Part {i}", d.Pages[i + (i > 2 ? 1 : 0)]);
        });
        // The same book as a scan: it is not needed twice
        Pdf(Path.Combine("books", "e36_98.pdf"), 7);
        Disc(d => [Entry(d, "BMW Series 3", null, Entry(d, "1998", null, Entry(d, "Wiring", "data/e36/e36_98.pdf")))]);
        var library = Build();
        var tree = library.GetTree(library.Models.Single().TreeCode, null);
        var book = Assert.Single(tree.Children);
        while (!book.Children[0].IsDocument)
            book = book.Children[0];
        Assert.Equal(["0070.0 Part 0", "0170.0 Part 1", "0270.0 Part 2", "0370.0 Part 3", "0470.0 Part 4", "0570.0 Part 5"], book.Children.Select(c => c.Name));
        Assert.Equal(2, library.ReadSheets(library.GetVersions(book.Children[2].DocKey!).Single()).Pages.Count);
    }
}
