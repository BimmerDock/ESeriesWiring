using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Tests;

public sealed class LibraryFileTests : IDisposable
{
    sealed class Now(Action<(long Done, long Total)> report) : IProgress<(long Done, long Total)>
    {
        public void Report((long Done, long Total) value) => report(value);
    }

    readonly MadeUpWds wds = new();

    string Stick => Path.Combine(wds.Folder, "stick");

    string OnStick => Path.Combine(Stick, "ESeriesWiring.wdslib");

    string Laptop => Path.Combine(wds.Folder, "laptop", "wds.wdslib");

    public void Dispose() => wds.Dispose();

    [Fact]
    public void A_library_gets_to_another_pc_as_one_file()
    {
        var here = wds.Build();
        LibraryFile.Copy(here.FilePath, OnStick, null, CancellationToken.None);
        var reports = new List<(long Done, long Total)>();
        LibraryFile.Copy(OnStick, Laptop, new Now(reports.Add), CancellationToken.None);
        Assert.Equal((new FileInfo(here.FilePath).Length, new FileInfo(here.FilePath).Length), reports[^1]);

        // Neither the file nor the originals are needed any more
        Directory.Delete(Stick, recursive: true);
        var there = WiringLibrary.Open(Laptop);
        Assert.Equal(here.Editions, there.Editions);
        Assert.Equal(here.Count(), there.Count());
        Assert.Equal(here.ReadDiagram(here.GetVersions("SP1")[0]).Texts.Select(t => t.Text), there.ReadDiagram(there.GetVersions("SP1")[0]).Texts.Select(t => t.Text));
        Assert.Equal([Laptop], Directory.GetFiles(Path.GetDirectoryName(Laptop)!));
    }

    [Fact]
    public void A_new_file_replaces_the_library_that_is_open()
    {
        var here = wds.Build();
        LibraryBuilder.Build(Laptop, [wds.Sources[1]], null, keep: false, null, CancellationToken.None);
        var old = WiringLibrary.Open(Laptop);
        Assert.Equal([12], old.Editions.Select(e => e.Id));
        _ = old.Count();
        LibraryFile.Copy(here.FilePath, Laptop, null, CancellationToken.None);
        Assert.Equal([15, 12], WiringLibrary.Open(Laptop).Editions.Select(e => e.Id));
    }

    [Fact]
    public void Nothing_is_replaced_by_a_damaged_foreign_or_cancelled_file()
    {
        byte[] good = File.ReadAllBytes(wds.Build().FilePath);
        LibraryFile.Copy(wds.LibraryFile, Laptop, null, CancellationToken.None);
        Directory.CreateDirectory(Stick);

        File.WriteAllBytes(OnStick, good[..(good.Length / 2)]);
        Assert.Throws<InvalidDataException>(() => LibraryFile.Copy(OnStick, Laptop, null, CancellationToken.None));
        foreach (byte[] foreign in new[] { new byte[5000], [], "PK a zip, a picture, anything else than a library"u8.ToArray() })
        {
            File.WriteAllBytes(OnStick, foreign);
            Assert.False(Assert.Throws<LibraryFormatException>(() => LibraryFile.Copy(OnStick, Laptop, null, CancellationToken.None)).IsNewer);
        }
        // From an app that is newer than this one: the version is at byte 60
        byte[] newer = [.. good];
        newer[63] = 99;
        File.WriteAllBytes(OnStick, newer);
        Assert.True(Assert.Throws<LibraryFormatException>(() => LibraryFile.Copy(OnStick, Laptop, null, CancellationToken.None)).IsNewer);

        File.WriteAllBytes(OnStick, good);
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => LibraryFile.Copy(OnStick, Laptop, new Now(_ => cancel.Cancel()), cancel.Token));
        Assert.Throws<ArgumentException>(() => LibraryFile.Copy(Laptop, Laptop, null, CancellationToken.None));

        Assert.Equal(good, File.ReadAllBytes(Laptop));
        Assert.Equal([Laptop], Directory.GetFiles(Path.GetDirectoryName(Laptop)!));
    }

    [Fact]
    public void Usable_files_are_found_the_newest_first()
    {
        wds.Build();
        string old = Path.Combine(Stick, "old.wdslib"), deeper = Path.Combine(Stick, "BMW", "new.wdslib");
        LibraryFile.Copy(wds.LibraryFile, old, null, CancellationToken.None);
        LibraryFile.Copy(wds.LibraryFile, deeper, null, CancellationToken.None);
        File.SetLastWriteTime(old, new DateTime(2026, 1, 1));
        File.WriteAllText(Path.Combine(Stick, "broken.wdslib"), "nothing");
        LibraryFile.Copy(wds.LibraryFile, Path.Combine(Stick, "too", "deep", "x.wdslib"), null, CancellationToken.None);
        var found = LibraryFile.Find([Stick, Path.Combine(wds.Folder, "not there"), Stick]);
        Assert.Equal([deeper, old], found.Select(f => f.Path));
        Assert.Equal([15, 12], found[0].Editions.Select(e => e.Id));
    }
}
