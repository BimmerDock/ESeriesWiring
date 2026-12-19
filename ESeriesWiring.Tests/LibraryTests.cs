using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Tests;

public sealed class LibraryTests : IDisposable
{
    readonly MadeUpWds wds = new();

    public void Dispose() => wds.Dispose();

    static CarCatalog Car(WiringLibrary library, int? edition = null) => new(library, library.Models.Single(), edition);

    [Fact]
    public void Finds_both_editions_newest_first()
    {
        Assert.Equal([15, 12], wds.Sources.Select(s => s.Edition));
        Assert.All(wds.Sources, s => Assert.Equal("us", s.Language));
    }

    [Fact]
    public void Prefers_a_complete_copy_and_skips_the_recycle_bin()
    {
        // Half a v12 without English, as a deleted one can look like
        string good = wds.Sources[1].Root;
        foreach (string name in new[] { "$Recycle.Bin", "A copy" })
        {
            string half = Path.Combine(wds.Folder, name, "WDS", "release");
            Directory.CreateDirectory(Path.Combine(half, "ch"));
            File.WriteAllText(Path.Combine(half, "ch", "ch_main.htm"), "");
            File.Copy(Path.Combine(good, "release", "version.js"), Path.Combine(half, "version.js"));
        }
        string bin = Path.Combine(wds.Folder, "$Recycle.Bin");
        new DirectoryInfo(bin).Attributes |= FileAttributes.Hidden | FileAttributes.System;
        Assert.Equal(good, wds.Sources[1].Root);

        Directory.Delete(good, recursive: true);
        var left = wds.Sources[1];
        Assert.Contains("A copy", left.Root);
        Assert.False(left.IsComplete || left.HasEnglish);
    }

    [Fact]
    public void Reads_the_models_with_picture_and_period()
    {
        var model = wds.Build().Models.Single();
        Assert.Equal("3", model.Series);
        Assert.Equal(["E99"], model.Chassis);
        Assert.Equal(("1998-09", "2005-03"), (model.From, model.To));
        Assert.NotNull(model.Picture);
        Assert.Equal([12, 15], model.Editions.Order());
    }

    [Fact]
    public void The_joint_tree_has_what_only_the_old_edition_has()
    {
        var library = wds.Build();
        var old = Car(library).FindDocument("SP_OLD");
        Assert.NotNull(old);
        Assert.Equal(12, old.Edition);
        Assert.Equal("Drive", Car(library).ParentOf(old)!.Name);
        Assert.Null(Car(library, 15).FindDocument("SP_OLD"));
        Assert.Null(Car(library, 12).FindDocument("SP_GONE"));
    }

    [Fact]
    public void Keeps_both_versions_of_a_changed_document_and_stores_equal_ones_once()
    {
        var library = wds.Build();
        var changed = library.GetVersions("SP1");
        Assert.Equal([15, 12], changed.Select(v => v.Edition));
        Assert.Equal("BR/GE", library.ReadDiagram(changed[0]).Texts[^1].Text);
        Assert.Equal("BR/SW", library.ReadDiagram(changed[1]).Texts[^1].Text);
        Assert.Single(library.GetVersions("SP2").Select(v => v.ContentId).Distinct());
        Assert.Single(library.GetVersions("E99_PA1").Select(v => v.ContentId).Distinct());
        Assert.Single(library.GetVersions("SP_OLD"));
    }

    [Fact]
    public void Reports_documents_that_the_original_lacks()
    {
        var library = wds.Build();
        Assert.Equal([new BuildProblem(15, "Night vision (SP_GONE)", "missing")], library.Problems());
        // An entry that leads nowhere is not offered at all, nor the folder that only had this one
        Assert.Null(Car(library).FindDocument("SP_GONE"));
        Assert.DoesNotContain(Car(library).Root.Descendants(), n => n.Name == "Night vision");
    }

    [Fact]
    public void Corrects_a_misspelled_link_of_the_original()
    {
        var root = new WdsNode { Name = "E60" };
        var folder = new WdsNode { Name = "Seat module" };
        folder.Children.Add(new WdsNode { Name = "FB-61002-K07", DocKey = "FB-61002-K07" });
        root.Children.Add(folder);
        root.Children.Add(new WdsNode { Name = "Power management", DocKey = "FB-610002-K07" });
        Assert.Empty(DeadLinks.Repair(root, new HashSet<string> { "FB-610002-K07" }));
        Assert.Equal(("Power management", "FB-610002-K07"), (folder.Children.Single().Name, folder.Children.Single().DocKey));
    }

    [Fact]
    public void Finds_the_diagrams_a_component_is_in()
    {
        var library = wds.Build();
        Assert.Equal(["SP1", "SP_OLD"], library.DiagramsWith("A1").Order(StringComparer.Ordinal));
        Assert.Equal(["SP2"], library.DiagramsWith("M2"));
    }

    [Fact]
    public void Searches_names_codes_and_texts()
    {
        var car = Car(wds.Build());
        Assert.Equal("M2", car.Search("m2", new())[0].Node.Code);
        Assert.Contains(car.Search("fuel pu", new()), h => h.Node.DocKey == "SP1");
        Assert.Contains(car.Search("ground", new()), h => h.Node.DocKey == "E99_PA1" && h.Kind == HitKind.Text);
        Assert.Empty(car.Search("zeppelin", new()));
        // What FTS would take for its own syntax
        Assert.Empty(car.Search("\" OR * (", new()));
    }

    [Fact]
    public void Pictures_are_found_with_and_without_extension()
    {
        var library = wds.Build();
        Assert.NotNull(library.ReadImage("pic1", 15));
        Assert.NotNull(library.ReadImage("pic1.png", 12));
        Assert.Null(library.ReadImage("nothing", 15));
    }

    [Fact]
    public void Reads_the_legend_with_its_pictures()
    {
        var library = wds.Build();
        var legend = library.ReadLegend()!;
        Assert.Equal(["symbol01", "symbol09"], legend.Symbols.Select(s => s.Name));
        Assert.Equal(["A box"], legend.Symbols[0].Text);
        Assert.Equal(["(1) One", "(2) Two"], legend.Symbols[1].Text);
        Assert.Equal((byte)'9', legend.Symbols[1].Picture[^1]);
        Assert.Equal([("BL", "Blue")], legend.Colours);
        // It belongs to no car, so it is neither counted nor found
        Assert.Equal(4, library.Count().Documents);
        Assert.Empty(library.SearchText("box"));
    }

    [Fact]
    public void The_legend_can_be_added_to_an_older_library()
    {
        string page = Path.Combine(wds.Sources[0].LanguageFolder, "e99", "symbols.htm"), old = Path.Combine(wds.Sources[1].LanguageFolder, "e99", "symbols.htm");
        string text = File.ReadAllText(page);
        File.Delete(page);
        File.Delete(old);
        // Stays open meanwhile, as it does in the app
        var library = wds.Build();
        Assert.Null(library.ReadLegend());
        Assert.False(LibraryBuilder.AddLegend(wds.LibraryFile, wds.Sources[0]));
        Assert.Null(library.ReadLegend());
        File.WriteAllText(page, text);
        Assert.True(LibraryBuilder.AddLegend(wds.LibraryFile, wds.Sources[0]));
        Assert.Equal(2, library.ReadLegend()!.Symbols.Count);
        // Once more does no harm
        Assert.True(LibraryBuilder.AddLegend(wds.LibraryFile, wds.Sources[0]));
        Assert.Equal(2, library.ReadLegend()!.Symbols.Count);
        Assert.Equal("BR/GE", library.ReadDiagram(library.GetVersions("SP1")[0]).Texts[^1].Text);
    }

    [Fact]
    public void An_edition_can_be_added_later()
    {
        LibraryBuilder.Build(wds.LibraryFile, [wds.Sources[1]], null, keep: false, null, CancellationToken.None);
        Assert.Equal([12], WiringLibrary.Open(wds.LibraryFile).Editions.Select(e => e.Id));
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(wds.LibraryFile, [wds.Sources[0]], null, keep: true, null, CancellationToken.None);
        var library = WiringLibrary.Open(wds.LibraryFile);
        Assert.Equal([15, 12], library.Editions.Select(e => e.Id));
        Assert.Equal(2, library.GetVersions("SP1").Count);
    }

    [Fact]
    public void A_cancelled_import_leaves_the_library_as_it_was()
    {
        wds.Build();
        WiringLibrary.ReleaseFiles();
        byte[] before = File.ReadAllBytes(wds.LibraryFile);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            LibraryBuilder.Build(wds.LibraryFile, wds.Sources, null, keep: false, null, new CancellationToken(canceled: true)));
        Assert.Equal(before, File.ReadAllBytes(wds.LibraryFile));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(wds.LibraryFile)!));
    }

    [Fact]
    public void Another_file_is_not_a_library()
    {
        string file = Path.Combine(wds.Folder, "other.wdslib");
        File.WriteAllText(file, "not a database, but long enough to look like one at first sight");
        Assert.ThrowsAny<Exception>(() => WiringLibrary.Open(file));
    }

    [Fact]
    public void The_wds_folders_stay_untouched()
    {
        var before = Snapshot();
        wds.Build();
        Assert.Equal(before, Snapshot());

        string[] Snapshot() => wds.Sources.SelectMany(s => Directory.GetFiles(s.Root, "*", SearchOption.AllDirectories))
            .Select(f => $"{f}|{new FileInfo(f).Length}|{File.GetLastWriteTimeUtc(f).Ticks}").Order().ToArray();
    }
}
