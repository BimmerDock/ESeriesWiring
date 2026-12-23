using ESeriesWiring.Core.Library;

namespace ESeriesWiring.Tests;

public sealed class MarkTests : IDisposable
{
    readonly MadeUpWds wds = new();

    string Other => Path.Combine(wds.Folder, "laptop", "wds.wdslib");

    static readonly DateTime Monday = new(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc), Tuesday = Monday.AddDays(1);

    public void Dispose() => wds.Dispose();

    static Mark Document(string key, bool starred = true, string note = "", DateTime? changed = null) => new("e99", MarkKind.Document, key, "Fuel pump", starred, note, changed ?? Monday);

    [Fact]
    public void Stars_and_notes_are_stored_beside_what_is_read()
    {
        var library = wds.Build();
        Assert.Empty(MarkStore.Read(library.FilePath));
        var component = new Mark("e99", MarkKind.Component, "A1", "Test unit", false, "Pin 3: broken\nrepaired", Monday);
        MarkStore.Save(library.FilePath, [Document("SP1"), component]);
        Assert.Equal([Document("SP1"), component], MarkStore.Read(library.FilePath));
        // The library that is open still reads
        Assert.NotEmpty(library.GetVersions("SP1"));

        MarkStore.Save(library.FilePath, [Document("sp1", starred: false, changed: Tuesday)]);
        var mark = MarkStore.Read(library.FilePath)[0];
        Assert.True(mark.IsEmpty);
        Assert.Equal((2, Tuesday), (MarkStore.Read(library.FilePath).Count, mark.Changed));
    }

    [Fact]
    public void Reading_in_again_keeps_them()
    {
        var library = wds.Build();
        MarkStore.Save(library.FilePath, [Document("SP1", note: "mine")]);
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(library.FilePath, [wds.Sources[0]], null, keep: true, null, CancellationToken.None);
        Assert.Equal("mine", Assert.Single(MarkStore.Read(library.FilePath)).Note);
        // Even when everything is made anew
        WiringLibrary.ReleaseFiles();
        LibraryBuilder.Build(library.FilePath, wds.Sources, null, keep: false, null, CancellationToken.None);
        Assert.Equal("mine", Assert.Single(MarkStore.Read(library.FilePath)).Note);
    }

    [Fact]
    public void They_go_to_another_pc_and_those_that_are_there_stay()
    {
        var library = wds.Build();
        LibraryFile.Copy(library.FilePath, Other, null, CancellationToken.None);
        MarkStore.Save(library.FilePath, [Document("SP1", note: "from the PC"), Document("SP2", changed: Tuesday), Document("SP_OLD", starred: false, changed: Tuesday)]);
        MarkStore.Save(Other, [Document("SP_NEW", note: "from the laptop"), Document("SP2", note: "old"), Document("SP_OLD")]);
        LibraryFile.Copy(library.FilePath, Other, null, CancellationToken.None);

        var marks = MarkStore.Read(Other).ToDictionary(m => m.Key);
        Assert.Equal(("from the PC", "from the laptop"), (marks["SP1"].Note, marks["SP_NEW"].Note));
        Assert.Equal((Tuesday, ""), (marks["SP2"].Changed, marks["SP2"].Note));
        // What was taken back does not return
        Assert.True(marks["SP_OLD"].IsEmpty);
    }

    [Fact]
    public void Two_different_notes_are_both_kept()
    {
        var here = Document("SP1", note: "30 A", changed: Tuesday);
        var there = Document("SP1", note: "Splice behind the glove box");
        var joint = MarkStore.Join(here, there);
        Assert.StartsWith("30 A\n", joint.Note);
        Assert.EndsWith("] Splice behind the glove box", joint.Note);
        // And not twice when the file goes back and forth
        Assert.Equal(joint, MarkStore.Join(joint, there));
        Assert.Equal(joint, MarkStore.Join(there, joint));
        // One that was only continued is one note
        Assert.Equal("30 A, measured", MarkStore.Join(here, here with { Note = "30 A, measured", Changed = Tuesday.AddHours(1) }).Note);
    }
}
