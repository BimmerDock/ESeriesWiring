using BimmerDock.Ista;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using Microsoft.Data.Sqlite;
using static ESeriesWiring.Tests.MadeUpIsta;

namespace ESeriesWiring.Tests;

public sealed class IstaTests : IDisposable
{
    static readonly VehicleFilter E87 = new() { Chassis = ["E87"] };

    readonly MadeUpWds wds = new("e87");

    public void Dispose() => wds.Dispose();

    static IReadOnlyDictionary<long, long[]> CarWith(params (long Property, long Value)[] values) => values.ToDictionary(v => v.Property, v => new[] { v.Value });

    // ---- Rules ---------------------------------------------------------------------------------------------------

    [Fact]
    public void A_rule_answers_yes_no_or_unknown()
    {
        var rule = IstaRule.Parse(All(Is(1, 10), Any(Is(2, 20), Built(true, 200703)), Not(Is(3, 30))))!;
        Assert.True(rule.Evaluate(CarWith((1, 10), (2, 20), (3, 31)), 200501));
        Assert.True(rule.Evaluate(CarWith((1, 10), (2, 21), (3, 31)), 200703));
        Assert.False(rule.Evaluate(CarWith((1, 10), (2, 21), (3, 31)), 200702));
        Assert.False(rule.Evaluate(CarWith((1, 11), (2, 20)), 200501));
        // Nothing is known of property 3
        Assert.Null(rule.Evaluate(CarWith((1, 10), (2, 20)), 200501));
    }

    [Fact]
    public void A_damaged_rule_is_no_rule()
    {
        byte[] good = All(Is(1, 10), Built(false, 200703));
        Assert.NotNull(IstaRule.Parse(good));
        Assert.Null(IstaRule.Parse(good[..^1]));
        Assert.Null(IstaRule.Parse([.. good, 0]));
        Assert.Null(IstaRule.Parse([1, 255, 255, 255, 127]));
        Assert.Null(IstaRule.Parse([]));
        Assert.Null(IstaRule.Parse(Enumerable.Repeat((byte)3, 5000).ToArray()));
    }

    [Fact]
    public void A_fit_survives_being_stored()
    {
        var fit = new CarFit([
            new FitEntry("E90", "N52", Steering.Left, FitEntry.Months(200503), FitEntry.Months(200703)),
            new FitEntry("E91", "N52", Steering.Left, FitEntry.Months(200503), FitEntry.Months(200703)),
            new FitEntry("E91", "", Steering.Unknown, 0, CarFit.Always)]);
        Assert.Equal(fit.Entries.ToHashSet(), CarFit.Read(fit.Write()).Entries.ToHashSet());

        VehicleFilter e90 = new() { Chassis = ["E90"] }, e91 = new() { Chassis = ["E91"] };
        Assert.True(fit.Applies(new VehicleFilter()));
        Assert.True(fit.Applies(e90 with { BuildMonth = new DateOnly(2007, 3, 1) }));
        Assert.False(fit.Applies(e90 with { BuildMonth = new DateOnly(2007, 4, 1) }));
        Assert.False(fit.Applies(e90 with { Steering = Steering.Right }));
        Assert.False(fit.Applies(e90 with { Engine = "N43" }));
        // Where ISTA says nothing about the engine, nothing is hidden
        Assert.True(fit.Applies(e91 with { Engine = "N43", Steering = Steering.Right }));
        Assert.False(fit.Applies(new VehicleFilter { Chassis = ["E92"] }));
    }

    // ---- Pages ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Reads_a_page_with_its_pictures_tables_and_films()
    {
        string text = IstaPageReader.Prepare("""
            <?xml version="1.0"?>
            <PINASSIGNMENT><DOCUMENTTITLE>A1 Test unit</DOCUMENTTITLE>
            <PINS><HEADING>Pins</HEADING><PINTABLE>
              <PINHEADROW><PINPIN>Pin</PINPIN><PINTYPE>Type</PINTYPE><PINDESCRIPTION>Name</PINDESCRIPTION><PINPORT>Contact</PINPORT></PINHEADROW>
              <PINBODYROW><PINPIN>1</PINPIN><PINTYPE>A</PINTYPE><PINDESCRIPTION>Ground</PINDESCRIPTION><PINPORT>X1</PINPORT></PINBODYROW>
            </PINTABLE></PINS>
            <PARAGRAPH>5 m<SUPERSCRIPT>2</SUPERSCRIPT></PARAGRAPH>
            <LIST TYPE="ARABIC"><LISTENTRY>One</LISTENTRY><LISTENTRY>Two</LISTENTRY></LIST>
            <GRAPHIC LINKID="G1"/><GRAPHIC LINKID="G2"/><GRAPHIC LINKID="G3" SRC="GRA-PIX-GR_A1.png"/></PINASSIGNMENT>
            """, [("G1", "ista5"), ("G2", "ista6.mp4")]);
        Assert.True(IstaPageReader.IsIstaPage(text));
        Assert.False(IstaPageReader.IsIstaPage("<body><h1>WDS</h1></body>"));

        var page = IstaPageReader.Read(text);
        Assert.Equal("A1 Test unit", page.Title);
        Assert.Equal(["ista5", "GR_A1.png"], page.Images);
        Assert.Equal(["ista6.mp4"], page.Videos);
        var table = Assert.Single(page.Blocks.OfType<DocTable>());
        Assert.Equal(2, table.Rows.Count);
        Assert.True(table.Rows[0].Cells[0].IsHeader);
        Assert.Equal(4, table.Rows[1].Cells.Count);
        var list = Assert.Single(page.Blocks.OfType<DocList>());
        Assert.True(list.Ordered);
        Assert.Equal(2, list.Items.Count);
        Assert.Contains("Ground", HtmlDocumentReader.PlainText(page));
    }

    // ---- Joining the trees ---------------------------------------------------------------------------------------

    static WdsNode Folder(string name, string? code, params WdsNode[] children)
    {
        var node = new WdsNode { Name = name, Code = code };
        node.Children.AddRange(children);
        return node;
    }

    static WdsNode Leaf(string key) => new() { Name = "About " + key, DocKey = key, Kind = DocKind.Diagram };

    [Fact]
    public void New_documents_go_where_wds_has_their_like()
    {
        var tree = Folder("E87", null, Folder("Complete vehicle", null,
            Folder("Body", null, Folder("Locks and doors", null, Leaf("D1"), Leaf("D2"), Leaf("D3"))),
            Folder("Components", null, Folder("A1 Test unit", "A1", Leaf("P1")))));
        var ista = Folder("E87", null, Folder("Complete vehicle", null,
            // Another name, but the same documents
            Folder("Central locking", null, Leaf("D1"), Leaf("D2"), Leaf("NEW1")),
            Folder("Body", null, Leaf("NEW2")),
            // By its code
            Folder("Units", null, Folder("A1 Control unit", "A1", Leaf("NEW3"))),
            Folder("Trailer", null, Leaf("NEW4"))));
        var merged = IstaMerger.Merge(tree, ista, key => key == "D1" ? 7 : 0);

        Assert.Equal("Locks and doors", ParentOf("NEW1"));
        Assert.Equal("Body", ParentOf("NEW2"));
        Assert.Equal("A1 Test unit", ParentOf("NEW3"));
        Assert.Equal("Trailer", ParentOf("NEW4"));
        // Nothing of WDS is lost, and nothing is there twice
        var keys = merged.Descendants().Where(n => n.IsDocument).Select(n => n.DocKey!).ToList();
        Assert.Equal(["D1", "D2", "D3", "NEW1", "NEW2", "NEW3", "NEW4", "P1"], keys.Order());
        Assert.Equal(7, merged.Descendants().Single(n => n.DocKey == "D1").Fit);

        string ParentOf(string key) => merged.Descendants().Single(n => n.Children.Any(c => c.DocKey == key)).Name;
    }

    // ---- Comparing versions --------------------------------------------------------------------------------------

    [Fact]
    public void Says_which_labels_a_newer_diagram_has_changed()
    {
        var older = SvgDiagramReader.Read(MadeUpWds.Svg("A1", "BR/SW"));
        var changes = VersionComparer.Compare(older, SvgDiagramReader.Read(MadeUpWds.Svg("A1", "BR/GE")));
        Assert.Equal(["BR/SW"], changes.Removed);
        Assert.Equal(["BR/GE"], changes.Added);
        Assert.True(VersionComparer.Compare(older, SvgDiagramReader.Read(MadeUpWds.Svg("A1", "BR / SW"))).IsNone);
        // The wire colours come first
        Assert.Equal(["GE/RT", "15A", "X10", "31L"], VersionComparer.Compare(SvgDiagramReader.Read(MadeUpWds.Svg("A1", "SW")),
            SvgDiagramReader.Read(string.Join("", new[] { "31L", "X10", "15A", "GE/RT" }.Select(l => $"""<text class="t1"><tspan x="60" y="120">{l}</tspan></text>"""))
                is var labels ? MadeUpWds.Svg("A1", "SW").Replace("</g></svg>", labels + "</g></svg>") : "")).Added);
        // A designation that is only translated in another way
        Assert.True(VersionComparer.Compare(SvgDiagramReader.Read(MadeUpWds.Svg("A1", "Fuel pump")), SvgDiagramReader.Read(MadeUpWds.Svg("A1", "Petrol pump"))).IsNone);
    }

    // ---- The import ----------------------------------------------------------------------------------------------

    IstaSource MakeIsta(string folder = "ista", string version = "4.10.10", string wire = "BR/VI") =>
        IstaSource.Find(new MadeUpIsta(Path.Combine(wds.Folder, folder), version, wire).Root, 0).Single();

    WiringLibrary Add(IstaSource ista)
    {
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(wds.LibraryFile, [], ista, keep: File.Exists(wds.LibraryFile), null, CancellationToken.None);
        return WiringLibrary.Open(wds.LibraryFile);
    }

    static CarCatalog Car(WiringLibrary library, string code, int? edition = null) => new(library, library.Models.Single(m => m.Code == code), edition);

    [Fact]
    public void Finds_an_ista_below_a_folder()
    {
        var made = new MadeUpIsta(Path.Combine(wds.Folder, "drive"));
        var source = Assert.Single(IstaSource.Find(wds.Folder, 2));
        Assert.Equal((made.Root, "4.10.10", "07/2020", true), (source.Root, source.Version, source.Date, source.IsComplete));
        // The folder with the databases is as good
        Assert.Equal(made.Root, IstaSource.TryOpen(Path.Combine(made.Root, "SQLiteDBs"))!.Root);

        File.Delete(Path.Combine(made.Root, "SQLiteDBs", "streamdataprimitive_OTHER.sqlite"));
        Assert.Equal(["streamdataprimitive_OTHER"], IstaSource.TryOpen(made.Root)!.Missing);
    }

    [Fact]
    public void Ista_is_added_and_nothing_of_wds_is_lost()
    {
        wds.Build();
        var library = Add(MakeIsta());
        Assert.Equal([100, 15, 12], library.Editions.Select(e => e.Id));
        Assert.True(library.Editions[0].IsIsta);

        var versions = library.GetVersions("SP1");
        Assert.Equal([100, 15, 12], versions.Select(v => v.Edition));
        Assert.Equal(["BR/VI", "BR/GE", "BR/SW"], versions.Select(v => library.ReadDiagram(v).Texts[^1].Text));

        var car = Car(library, "e87");
        Assert.NotNull(car.FindDocument("SP_OLD"));
        Assert.NotNull(car.FindDocument("SP_NEW"));
        Assert.Null(car.FindDocument("SP_E84"));
        Assert.Null(car.FindDocument("SP_F30"));
        Assert.Null(car.FindDocument("SP_BIKE"));
        // Each edition can still be looked at alone
        Assert.Null(Car(library, "e87", 12).FindDocument("SP_NEW"));
        Assert.Null(Car(library, "e87", 100).FindDocument("SP_OLD"));
        Assert.NotNull(car.Model.Picture);
    }

    [Fact]
    public void A_car_that_wds_does_not_have_comes_from_ista()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e84");
        Assert.Equal([100], car.Model.Editions);
        var node = car.FindDocument("SP_E84")!;
        Assert.Equal("All-wheel drive", car.ParentOf(node)!.Name);
        Assert.Null(car.FindDocument("SP_NEW"));
        Assert.Equal(["N20"], car.Engines);
        // Of the components without documents only those that a diagram names
        Assert.True(car.IsComponent("A1"));
        Assert.False(car.IsComponent("A77"));
    }

    [Fact]
    public void An_ista_is_enough_without_a_wds()
    {
        var library = Add(MakeIsta());
        Assert.True(Assert.Single(library.Editions).IsIsta);
        Assert.Contains(library.Models, m => m.Code == "e84");
        Assert.All(library.Models, m => Assert.Null(m.Picture));
        Assert.Null(library.ReadLegend());

        var car = Car(library, "e87");
        Assert.NotNull(car.FindDocument("SP1"));
        Assert.NotNull(car.FindDocument("SP_NEW"));
        Assert.Equal("BR/VI", library.ReadDiagram(Assert.Single(library.GetVersions("SP1"))).Texts[^1].Text);
        Assert.Contains(car.Search("A1", new VehicleFilter()), h => h.Kind == HitKind.Component);
        Assert.NotEmpty(library.SearchEntries("A1"));

        // A WDS can still follow
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(wds.LibraryFile, wds.Sources, null, keep: true, null, CancellationToken.None);
        library = WiringLibrary.Open(wds.LibraryFile);
        Assert.Equal([100, 15, 12], library.Editions.Select(e => e.Id));
        car = Car(library, "e87");
        Assert.NotNull(car.FindDocument("SP_OLD"));
        Assert.NotNull(car.FindDocument("SP_NEW"));
        Assert.NotNull(car.Model.Picture);
        Assert.NotNull(library.ReadLegend());
    }

    [Fact]
    public void What_ista_has_in_no_folder_is_still_there()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e84");
        Assert.Equal(["More documents", "Help"], car.PathTo(car.FindDocument("HI_E84")!).Select(n => n.Name).Where(n => n is "More documents" or "Help"));
        Assert.Null(Car(library, "e87").FindDocument("HI_E84"));
        // ISTA does not say what car it is for: most likely not for one of ours
        Assert.Null(car.FindDocument("HI_ALL"));
    }

    [Fact]
    public void A_document_for_cars_from_a_certain_day_is_there()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e84");
        VehicleFilter e84 = new() { Chassis = ["E84"] };
        var node = car.FindDocument("HI_DAY")!;
        // Until 02/2012, in the month of the change, and later
        Assert.Equal([false, true, true], new[] { 2, 3, 4 }.Select(month => car.Applies(node, e84 with { BuildMonth = new DateOnly(2012, month, 1) })));
        Assert.Null(Car(library, "e87").FindDocument("HI_DAY"));
    }

    [Fact]
    public void The_bus_diagrams_have_a_folder_of_their_own()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e87");
        WdsNode before = car.FindDocument("E87_03_2004")!, after = car.FindDocument("E87_03_2007")!;
        Assert.Equal("Bus systems", car.ParentOf(before)!.Name);
        Assert.Equal("Bus systems (E87) (as of 2004_03)", before.Name);
        Assert.Equal("Bus systems (E87) (as of 2007_03)", after.Name);
        Assert.False(car.Applies(before, E87 with { BuildMonth = new DateOnly(2009, 6, 1) }));
        Assert.True(car.Applies(after, E87 with { BuildMonth = new DateOnly(2009, 6, 1) }));
        Assert.Null(car.FindDocument("E87"));
        Assert.Null(Car(library, "e84").FindDocument("E87_03_2004"));
    }

    [Fact]
    public void A_bus_diagram_has_the_sizes_of_its_style_sheet()
    {
        var diagram = SvgDiagramReader.Read(BusDiagram);
        Assert.True(diagram.IsBusDiagram);
        Assert.Empty(WireMap.Of(diagram).Wires);
        Assert.Empty(WireMap.Of(diagram).Pieces);
        Assert.False(SvgDiagramReader.Read(MadeUpWds.Svg("A1", "GR")).IsBusDiagram);
        // The name that only some cars have is hidden
        Assert.Equal([("K-CAN", 42d), ("JBE", 40d), ("SHD", 40d)], diagram.Texts.Select(t => (t.Text, t.Size)));
        Assert.Equal([(null, 10d), ("#FFFFFF", 5d), ("#FFFFFF", 5d)], diagram.Shapes.Select(s => (s.Fill, s.StrokeWidth)));
    }

    // ---- Chassis numbers -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("va1 0500", "VA10500")]
    [InlineData("VAI-O5OO", "VA10500")]
    [InlineData(" wbaAA1100VA10500 ", "WBAAA1100VA10500", false)]
    [InlineData("WBAAA11000VA10500", "WBAAA11000VA10500")]
    [InlineData("battery", null)]
    [InlineData("A10500", null)]
    [InlineData("", null)]
    public void A_chassis_number_is_recognized(string text, string? number, bool isOne = true) => Assert.Equal(isOne ? number : null, Vin.Parse(text));

    [Fact]
    public void A_chassis_number_finds_the_car()
    {
        wds.Build();
        Assert.False(WiringLibrary.Open(wds.LibraryFile).HasVins);
        Assert.Null(WiringLibrary.Open(wds.LibraryFile).FindCar("VA10500"));

        var library = Add(MakeIsta());
        Assert.True(library.HasVins);
        var car = new VinCar("AA11", "E87", "N52", Steering.Left, "130i", new DateOnly(2005, 3, 1), IsAutomatic: false);
        foreach (string number in new[] { "VA10000", "VA10500", "VA10999", "WBAAA11000VA10500" })
            Assert.Equal(car, library.FindCar(number));
        Assert.Equal("e87", library.ModelOf(car)!.Code);
        Assert.Equal(("AA12", true), (library.FindCar("VA11000")!.Type, library.FindCar("VA11000")!.IsAutomatic));
        Assert.Equal("AA12", library.FindCar("WBAAA19000VA11000")!.Type);
        Assert.Equal(("E84", (bool?)null), (library.FindCar("WBAAA14000VA20000")!.Chassis, library.FindCar("VA20000")!.IsAutomatic));
        // Only in the list of the cars put together elsewhere
        Assert.Equal(Steering.Right, library.FindCar("VK10001")!.Steering);

        Assert.Null(library.FindCar("VA11001"));
        Assert.Null(library.FindCar("0000000"));
        // Later cars: one with a number of its own, one that ends like an E87
        Assert.Null(library.FindCar("VF10500"));
        Assert.Null(library.FindCar("WBAAA15000VA10500"));
        // An E-series car the library has no diagrams for
        Assert.Equal("E36", library.FindCar("0010500")!.Chassis);
        Assert.Null(library.ModelOf(library.FindCar("0010500")!));
    }

    // ---- Equipment -----------------------------------------------------------------------------------------------

    [Fact]
    public void A_fit_with_needs_survives_being_stored()
    {
        Need xenon = Need.Parse("S522"), heater = Need.Parse("&(Cihka,S536)");
        var fit = new CarFit([new("E87", "N52", Steering.Left, 10, 20, xenon), new("E87", "N43", Steering.Left, 10, 20, heater), new("E87", "N43", Steering.Right, 10, 20, xenon), new("E87", "N20", Steering.Left, 10, 20)]);
        var read = CarFit.Read(fit.Write());
        Assert.Equal(fit.Entries.Select(e => (e.Engine, e.Steering, e.Need?.ToString())).Order(), read.Entries.Select(e => (e.Engine, e.Steering, e.Need?.ToString())).Order());
        Assert.Equal("S522", read.NeedOf(E87 with { Engine = "N52" })!.ToString());
        Assert.Equal("|(&(Cihka,S536),S522)", read.NeedOf(E87 with { Engine = "N43" })!.ToString());
        // Some of the cars need nothing
        Assert.Null(read.NeedOf(E87));
        HashSet<string> noXenon = ["522"];
        Assert.False(read.Applies(E87 with { Engine = "N52" }, noXenon));
        Assert.True(read.Applies(E87 with { Engine = "N43" }, noXenon));
        Assert.True(read.Applies(E87 with { Engine = "N52" }));
    }

    [Fact]
    public void What_a_document_needs_is_said()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e87");
        WdsNode xenon = car.FindDocument("SP_XENON")!, halogen = car.FindDocument("SP_HALOGEN")!, heater = car.FindDocument("SP_HEATER")!, alpina = car.FindDocument("SP_ALPINA")!;
        Assert.Equal(["S522", "!S522", "&(S536,|(Cihka,Cihkr))", "|(Ephone_a,S920)"], new[] { xenon, halogen, heater, alpina }.Select(n => car.NeedOf(n, E87)!.ToString()));
        Assert.Null(car.NeedOf(car.FindDocument("SP_NEW")!, E87));
        Assert.Equal("Xenon light", library.NameOf(NeedKind.Option, "522"));
        Assert.Equal("Automatic air conditioning", library.NameOf(NeedKind.ControlUnit, "ihka"));
        Assert.Equal("123", library.NameOf(NeedKind.Option, "123"));
        Assert.Equal(["522", "536", "920"], car.Options.Order());
        Assert.Empty(Car(library, "e84").Options);

        // Two folders of the same name, that only differ in what the car must have, are one
        var folder = car.ParentOf(xenon)!;
        Assert.Same(folder, car.ParentOf(halogen));
        Assert.Equal("Headlight", folder.Name.Split(" (")[0]);
        Assert.Null(car.NeedOf(folder, E87));
    }

    [Fact]
    public void Equipment_marks_but_hides_nothing()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e87");
        WdsNode[] all = [car.FindDocument("SP_XENON")!, car.FindDocument("SP_HALOGEN")!, car.FindDocument("SP_HEATER")!, car.FindDocument("SP_ALPINA")!, car.FindDocument("SP_NEW")!];
        Assert.DoesNotContain(all, n => car.IsForOther(n, E87));
        var withXenon = E87 with { Equipment = new HashSet<string> { "522" } };
        Assert.Equal([false, true, true, false, false], all.Select(n => car.IsForOther(n, withXenon)));
        Assert.All(all, n => Assert.True(car.Applies(n, withXenon)));
    }

    [Fact]
    public void What_a_type_was_never_sold_with_is_hidden()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e87");
        WdsNode xenon = car.FindDocument("SP_XENON")!, halogen = car.FindDocument("SP_HALOGEN")!, heater = car.FindDocument("SP_HEATER")!, alpina = car.FindDocument("SP_ALPINA")!;
        // Only those that some rule asks for
        Assert.Equal(["522", "536"], library.OptionsOf("AA12")!.Codes.Order());
        Assert.Equal(200703, library.OptionsOf("AA12")!.From);
        Assert.Null(library.OptionsOf("AA14"));

        var old = E87 with { Type = "AA11", BuildMonth = new DateOnly(2006, 6, 1) };
        Assert.True(library.KnowsOptionsOf(old));
        Assert.True(car.Applies(xenon, old));
        Assert.True(car.Applies(halogen, old));
        Assert.False(car.Applies(heater, old));
        // No type at all could have it, so ISTA just does not say; and there is the telephone
        Assert.True(car.Applies(alpina, old));
        Assert.True(library.IsUnavailable("536", old));
        Assert.False(library.IsUnavailable("920", old));

        // For a retrofit
        Assert.True(car.Applies(heater, old with { ShowUnavailable = true }));
        Assert.True(car.Applies(heater, old with { Equipment = new HashSet<string> { "536" } }));
        // Before the list starts, for another type, and without a type
        Assert.True(car.Applies(heater, old with { BuildMonth = new DateOnly(2005, 6, 1) }));
        Assert.True(car.Applies(heater, E87 with { Type = "AA12", BuildMonth = new DateOnly(2008, 6, 1) }));
        Assert.True(car.Applies(heater, old with { Type = null }));
    }

    [Fact]
    public void The_facelift_is_told_from_the_car_before_it()
    {
        wds.Build();
        var library = Add(MakeIsta());
        var car = Car(library, "e87");
        WdsNode before = car.FindDocument("SP1")!, after = car.FindDocument("SP_NEW")!;
        VehicleFilter in2005 = E87 with { BuildMonth = new DateOnly(2005, 6, 1) }, in2009 = E87 with { BuildMonth = new DateOnly(2009, 6, 1) };
        Assert.False(car.Applies(after, in2005));
        Assert.True(car.Applies(after, in2009));
        Assert.False(car.Applies(before, E87 with { Engine = "N43" }));
        Assert.True(car.Applies(after, E87 with { Engine = "N43" }));
        Assert.True(car.Applies(after, E87));
    }

    [Fact]
    public void Films_and_pictures_of_a_page_can_be_shown()
    {
        var library = Add(MakeIsta());
        var version = library.GetVersions("FB_A1").Single();
        var page = library.ReadDocument(version);
        Assert.Equal("How the test unit works", page.Title);
        Assert.NotNull(library.ReadImage(Assert.Single(page.Images.Distinct()), version.Edition));
        // It is in two places, and in neither of them the page shows a gap
        Assert.Equal(2, page.Images.Count());

        string file = Path.Combine(wds.Folder, "film.mp4");
        Assert.True(library.ExtractVideo(Assert.Single(page.Videos), file));
        Assert.Equal(Film, File.ReadAllBytes(file));
        Assert.False(library.ExtractVideo("ista1.mp4", file + "2"));
        Assert.False(File.Exists(file + "2"));
    }

    [Fact]
    public void Another_ista_takes_the_place_of_the_first()
    {
        wds.Build();
        Add(MakeIsta());
        var library = Add(MakeIsta("newer", "4.20.20", "GE"));
        Assert.Equal(["4.20.20", "15.0", "12.0"], library.Editions.Select(e => e.Version));
        Assert.Equal(["GE", "BR/GE", "BR/SW"], library.GetVersions("SP1").Select(v => library.ReadDiagram(v).Texts[^1].Text));
        Assert.NotNull(Car(library, "e87").FindDocument("SP_OLD"));

        // Reading in a WDS again keeps the ISTA
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(wds.LibraryFile, [wds.Sources[0]], null, keep: true, null, CancellationToken.None);
        library = WiringLibrary.Open(wds.LibraryFile);
        Assert.Equal([100, 15, 12], library.GetVersions("SP1").Select(v => v.Edition));
        Assert.NotNull(Car(library, "e87").FindDocument("SP_NEW"));
        Assert.DoesNotContain(library.Problems(), p => p.Edition == 100);
    }

    [Fact]
    public void A_library_of_the_first_version_opens_and_takes_ista()
    {
        wds.Build();
        WiringLibrary.ReleaseFiles();
        using (var connection = new SqliteConnection($"Data Source={wds.LibraryFile};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE fit; DROP TABLE document_fit; DROP TABLE video; ALTER TABLE entry DROP COLUMN fit; PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }
        var old = WiringLibrary.Open(wds.LibraryFile);
        Assert.NotNull(Car(old, "e87").FindDocument("SP_OLD"));
        Assert.NotEmpty(old.SearchEntries("ashtray"));

        var library = Add(MakeIsta());
        Assert.Equal([100, 15, 12], library.Editions.Select(e => e.Id));
        Assert.Contains(library.SearchEntries("transfer"), e => e.DocKey == "SP_E84" && e.Fit > 0);
    }

    [Fact]
    public void The_ista_folder_stays_untouched()
    {
        var ista = MakeIsta();
        var before = State();
        Add(ista);
        Assert.Equal(before, State());

        List<(string, long, DateTime)> State() => new DirectoryInfo(Path.Combine(wds.Folder, "ista")).EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => (f.FullName, f.Length, f.LastWriteTimeUtc)).Order().ToList();
    }
}
