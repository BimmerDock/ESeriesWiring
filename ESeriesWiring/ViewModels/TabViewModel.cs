using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesWiring.Controls;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Documents;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>The version of a document in one edition, or in several that have the same one, as a button above it.</summary>
public sealed class VersionChoice(TabViewModel owner, IReadOnlyList<DocVersion> versions) : ObservableObject
{
    public DocVersion Version { get; } = versions[0];

    public string Text => string.Join(" = ", versions.Select(v => Labels.Edition(v.Edition)));

    public string ToolTip => Loc.T("Doc.Version.Tip", string.Join(", ", versions.Select(v => LibraryService.Library?.Editions.FirstOrDefault(e => e.Id == v.Edition)?.Date)));

    public bool IsSelected
    {
        get => owner.Version?.ContentId == Version.ContentId;
        set { if (value) owner.Version = Version; }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsSelected));

    public override string ToString() => Text;
}

/// <summary>A tab with the document it shows and the ones before and after it.</summary>
public sealed class TabViewModel : ObservableObject
{
    readonly List<WdsNode> history = [];
    int position = -1;
    DocVersion? version;
    /// <summary>What is shown as a page. Built again for paper, in its colours.</summary>
    Func<FlowDocument>? build;
    CancellationTokenSource? listing;
    int loading;
    WireViewModel? wire;

    public TabViewModel(WorkspaceViewModel workspace)
    {
        Workspace = workspace;
        BackCommand = new RelayCommand(() => Go(-1), () => CanGoBack);
        ForwardCommand = new RelayCommand(() => Go(1), () => CanGoForward);
    }

    public WorkspaceViewModel Workspace { get; }

    public ICommand BackCommand { get; }

    public ICommand ForwardCommand { get; }

    public WdsNode? Node => history.ElementAtOrDefault(position);

    public string Title { get; private set; } = "";

    public string Detail { get; private set; } = "";

    public string Glyph => Node == null ? "" : Labels.Glyph(Node.Kind);

    public string KindText => Node == null ? "" : Labels.Kind(Node.Kind);

    /// <summary>The star and the note of the document.</summary>
    public MarkViewModel? Mark { get; private set; }

    /// <summary>What the car must have for the document, or null.</summary>
    public NeedNote? Need { get; private set; }

    /// <summary>The folders above the document.</summary>
    public string Place { get; private set; } = "";

    public Diagram? Diagram { get; private set; }

    public FlowDocument? Page { get; private set; }

    public ImageSource? Picture { get; private set; }

    /// <summary>The pages of a PDF manual.</summary>
    public SheetsViewModel? Sheets { get; private set; }

    /// <summary>Instead of the document: it is missing or damaged.</summary>
    public string? Problem { get; private set; }

    /// <summary>The retrofit list is being made from the diagrams.</summary>
    public bool IsListing { get; private set; }

    /// <summary>The original page ends in the middle.</summary>
    public bool IsTruncated { get; private set; }

    /// <summary>The wire that is being followed. It is looked for again in every diagram that is opened after this one.</summary>
    public WireViewModel? Wire
    {
        get => wire;
        private set
        {
            if (wire == value)
                return;
            // The tab it comes from may still show it
            if (wire != null && Workspace.AllTabs.All(t => t == this || t.wire != wire))
                wire.Stop();
            SetProperty(ref wire, value);
            OnPropertyChanged(nameof(ShownWire));
            Workspace.OnWireChanged(this);
        }
    }

    /// <summary>The wire when it is in the diagram that is open now.</summary>
    public WireViewModel? ShownWire => IsDiagram && wire != null && wire.Diagram == Diagram ? wire : null;

    public bool IsDiagram => Diagram != null;

    public bool IsPage => Page != null;

    public bool IsPicture => Picture != null;

    public bool IsSheets => Sheets != null;

    /// <summary>There is a box for a text that is to be marked.</summary>
    public bool CanFind => IsDiagram || IsSheets;

    public bool CanZoom => Problem == null && (IsDiagram || IsPicture || IsPage || IsSheets);

    /// <summary>There is something to print or save.</summary>
    public bool CanSave => CanZoom;

    public bool CanGoBack => position > 0;

    public bool CanGoForward => position < history.Count - 1;

    /// <summary>Only when the editions differ: otherwise there is nothing to choose.</summary>
    public IReadOnlyList<VersionChoice> Versions { get; private set; } = [];

    public bool HasVersions => Versions.Count > 0;

    /// <summary>"Corrected in v15: 15A → 20A", "only in v12", "the same in v12 and v15"</summary>
    public string VersionText { get; private set; } = "";

    /// <summary>The newest version says something else than the one before it, and not only in other words.</summary>
    public bool IsChanged { get; private set; }

    public bool IsOldOnly { get; private set; }

    public string? VersionTip => HasVersions ? versionTip ?? Loc.T("Doc.Changed.Tip") : null;

    string? versionTip;

    public DocVersion? Version
    {
        get => version;
        set
        {
            if (value == null || version == value)
                return;
            version = value;
            foreach (var choice in Versions)
                choice.Refresh();
            _ = LoadAsync();
        }
    }

    public void Show(WdsNode node)
    {
        if (Node?.DocKey == node.DocKey && Node != null)
            return;
        history.RemoveRange(position + 1, history.Count - position - 1);
        history.Add(node);
        position++;
        Open();
    }

    /// <summary>Shows a document and, once it is there, the wire in it.</summary>
    public void Follow(WdsNode node, WireViewModel from)
    {
        Wire = from;
        Show(node);
    }

    public void SelectWire(Wire? selected) =>
        Wire = selected == null || Diagram == null || Node?.DocKey == null || Workspace.Car == null ? null
            : new WireViewModel(Workspace.Car, Workspace.Filter, Node.DocKey, Diagram, selected);

    /// <summary>For another filter, edition or language.</summary>
    public void RefreshForFilter()
    {
        Need = Node == null ? null : Labels.NoteOf(Workspace.Car, Node, Workspace.Filter);
        OnPropertyChanged(nameof(Need));
        if (wire != null && wire.Diagram == Diagram)
            SelectWire(wire.Wire);
        if (PinListPage.CodeOf(Node?.DocKey) != null)
            _ = LoadAsync();
    }

    /// <summary>The tab is closed: nothing is to be searched for it any more.</summary>
    public void Close()
    {
        listing?.Cancel();
        SelectWire(null);
    }

    /// <summary>The page once more, black on white; null when something else is shown.</summary>
    public FlowDocument? BuildForPaper()
    {
        if (build?.Invoke() is not { } page)
            return null;
        PageBuilder.UsePaperColours(page);
        return page;
    }

    public void Go(int step)
    {
        if (position + step < 0 || position + step >= history.Count)
            return;
        position += step;
        Open();
    }

    /// <summary>The language of the app has changed.</summary>
    public void Refresh()
    {
        Describe();
        Sheets?.Refresh();
        if (PinListPage.CodeOf(Node?.DocKey) != null)
            _ = LoadAsync();
        _ = CompareAsync();
    }

    void Open()
    {
        if (LibraryService.Library is not { } library || Node is not { } node)
            return;
        var versions = library.GetVersions(node.DocKey!);
        // The chosen edition first, otherwise the newest one that has the document
        version = versions.FirstOrDefault(v => v.Edition == Workspace.Edition) ?? versions.FirstOrDefault();
        allVersions = versions;
        Describe();
        _ = LoadAsync();
        _ = CompareAsync();
    }

    IReadOnlyList<DocVersion> allVersions = [];

    void Describe()
    {
        if (Node is not { } node || LibraryService.Library is not { } library)
            return;
        (Title, Detail) = Labels.Title(Workspace.Car, node);
        Mark = Workspace.Car == null ? null : new MarkViewModel(Workspace.Car.Model.TreeCode, MarkKind.Document, node.DocKey!, Title);
        Need = Labels.NoteOf(Workspace.Car, node, Workspace.Filter);
        Place = Workspace.Car == null ? "" : string.Join(" › ", Workspace.Car.PathTo(node).Select(n => n.Name));

        var contents = allVersions.GroupBy(v => v.ContentId).Select(g => g.ToList()).ToList();
        Versions = contents.Count > 1 ? contents.Select(c => new VersionChoice(this, c)).ToList() : [];
        // The manuals are for their own model year, not older versions of something
        bool isManual = allVersions is [{ Edition: LibraryEdition.Manuals }];
        IsOldOnly = library.Editions.Count > 1 && !isManual && allVersions.Count == 1 && allVersions[0].Edition != library.Editions[0].Id;
        // What has changed is found out by CompareAsync
        IsChanged = false;
        versionTip = null;
        VersionText = isManual ? Loc.T("Doc.Manual") : library.Editions.Count < 2 || allVersions.Count == 0 ? ""
            : contents.Count > 1 ? Loc.T("Doc.Comparing")
            : allVersions.Count == 1 ? Loc.T("Doc.Only", In(allVersions[0].Edition))
            : Loc.T("Doc.Same", string.Join(" = ", allVersions.Select(v => Labels.Edition(v.Edition))));
        foreach (string name in new[] { nameof(IsChanged), nameof(Mark), nameof(Node), nameof(Title), nameof(Detail), nameof(Need), nameof(Glyph), nameof(KindText), nameof(Place), nameof(CanGoBack), nameof(CanGoForward), nameof(Versions), nameof(HasVersions), nameof(VersionText), nameof(VersionTip), nameof(IsOldOnly) })
            OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>"in ISTA", "a v15-ben"</summary>
    static string In(int edition) => edition == LibraryEdition.Ista ? Loc.T("Doc.InIsta") : Loc.T("Doc.InWds", Labels.Edition(edition));

    /// <summary>Says what the newest version has changed compared to the one before it.</summary>
    async Task CompareAsync()
    {
        const int Most = 5;
        if (LibraryService.Library is not { } library || Node is not { } node || !HasVersions)
            return;
        var newer = Versions[0].Version;
        var older = Versions[1].Version;
        string text;
        string? tip = null;
        bool changed = true;
        try
        {
            if (node.Kind == DocKind.Diagram)
            {
                var changes = await Task.Run(() => VersionComparer.Compare(library.ReadDiagram(older), library.ReadDiagram(newer)));
                changed = !changes.IsNone;
                text = !changed ? Loc.T("Doc.SameContent", Labels.Edition(older.Edition))
                    : changes is { Removed: [var from], Added: [var to] } ? Loc.T("Doc.Changed.What", In(newer.Edition), $"{from} → {to}")
                    : Loc.T("Doc.Changed.What", In(newer.Edition), string.Join("   ", new[] { Short("−", changes.Removed), Short("+", changes.Added) }.Where(t => t.Length > 0)));
                if (changed)
                    tip = string.Join("\n\n", new[] { List("Doc.Changed.Removed", changes.Removed), List("Doc.Changed.Added", changes.Added) }.Where(t => t.Length > 0));
            }
            else
            {
                changed = !await Task.Run(() => VersionComparer.SameText(library.ReadDocument(older), library.ReadDocument(newer)));
                text = changed ? Loc.T("Doc.Changed", In(newer.Edition)) : Loc.T("Doc.SameContent", Labels.Edition(older.Edition));
            }
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            text = Loc.T("Doc.Changed", In(newer.Edition));
        }
        if (node != Node || Versions.Count == 0 || Versions[0].Version != newer)
            return;
        (VersionText, versionTip, IsChanged) = (text, tip, changed);
        foreach (string name in new[] { nameof(VersionText), nameof(VersionTip), nameof(IsChanged) })
            OnPropertyChanged(name);

        static string Short(string sign, IReadOnlyList<string> labels) =>
            labels.Count == 0 ? "" : $"{sign} {string.Join(", ", labels.Take(Most))}{(labels.Count > Most ? "…" : "")}";

        static string List(string title, IReadOnlyList<string> labels) =>
            labels.Count == 0 ? "" : $"{Loc.T(title)}\n{string.Join(", ", labels.Take(60))}{(labels.Count > 60 ? "…" : "")}";
    }

    async Task LoadAsync()
    {
        int ticket = ++loading;
        listing?.Cancel();
        if (LibraryService.Library is not { } library || Node is not { } node)
            return;
        if (PinListPage.CodeOf(node.DocKey) is { } module)
        {
            await ListAsync(library, module, ticket);
            return;
        }
        if (version is not { } wanted)
        {
            Set(problem: Loc.T("Doc.Missing", node.DocKey!));
            return;
        }
        try
        {
            if (wanted.Edition == LibraryEdition.Manuals)
            {
                var sheets = new SheetsViewModel(library, await Task.Run(() => library.ReadSheets(wanted)));
                if (ticket != loading)
                    return;
                Set(sheets: sheets);
                await sheets.DrawAsync();
                return;
            }
            if (node.Kind == DocKind.Diagram)
            {
                var diagram = await Task.Run(() =>
                {
                    var read = library.ReadDiagram(wanted);
                    // Found here already, so that the first movement of the mouse does not have to wait for them
                    WireMap.Of(read);
                    return read;
                });
                if (ticket == loading)
                    Set(diagram);
                return;
            }
            var (page, picture) = await Task.Run(() =>
            {
                var document = library.ReadDocument(wanted);
                return (document, document.IsPicture ? Labels.Picture(library.ReadImage(document.Images.First(), wanted.Edition)) : null);
            });
            if (ticket != loading)
                return;
            if (picture != null)
            {
                Set(picture: picture, truncated: page.IsTruncated);
                return;
            }
            ShowPage(page, name => Labels.Picture(library.ReadImage(name, wanted.Edition)));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Error($"{node.DocKey} cannot be shown", ex);
            if (ticket == loading)
                Set(problem: Loc.T("Doc.Damaged", node.DocKey!, ex.Message));
        }
    }

    void ShowPage(WdsDocument page, Func<string, ImageSource?> image)
    {
        var builder = new PageBuilder(image, code => Workspace.Car?.IsComponent(code) == true, Workspace.OpenCode,
            clicked => Workspace.Enlarged = new EnlargedPicture(clicked, Title, Detail, null),
            film => _ = Workspace.PlayAsync(film, Title));
        Set(page: builder.Build(page), truncated: page.IsTruncated);
        build = () => builder.Build(page);
    }

    /// <summary>Makes the retrofit list of a module for the car as it is told by the filter.</summary>
    async Task ListAsync(WiringLibrary library, string module, int ticket)
    {
        if (Workspace.Car is not { } car)
            return;
        var filter = Workspace.Filter;
        var cancel = listing = new CancellationTokenSource();
        Set(listing: true);
        try
        {
            var list = await Task.Run(() => PinList.Of(library, car, filter, module, cancel.Token), cancel.Token);
            if (ticket == loading)
                ShowPage(PinListPage.Build(list, car, Workspace.CarText, Workspace.HasFilter), _ => null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is AggregateException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Error($"The wires of {module} cannot be listed", ex);
            if (ticket == loading)
                Set(problem: Loc.T("Doc.Damaged", module, ex.Message));
        }
    }

    void Set(Diagram? diagram = null, FlowDocument? page = null, ImageSource? picture = null, SheetsViewModel? sheets = null, string? problem = null, bool truncated = false, bool listing = false)
    {
        Diagram = diagram;
        Page = page;
        Picture = picture;
        Sheets = sheets;
        Problem = problem;
        IsTruncated = truncated;
        IsListing = listing;
        build = null;
        foreach (string name in new[] { nameof(Diagram), nameof(Page), nameof(Picture), nameof(Sheets), nameof(Problem), nameof(IsTruncated), nameof(IsListing), nameof(ShownWire), nameof(CanSave), nameof(IsDiagram), nameof(IsPage), nameof(IsPicture), nameof(IsSheets), nameof(CanFind), nameof(CanZoom) })
            OnPropertyChanged(name);
        if (diagram != null && wire != null && wire.Diagram != diagram)
            SelectWire(WireMap.Of(diagram).Find(wire.Wire, anyColour: wire.DocKey == Node?.DocKey));
        Workspace.OnWireChanged(this);
    }

    public override string ToString() => Title;
}
