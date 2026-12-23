using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>"All", "v15" or "v12" above the tree.</summary>
public sealed class EditionChoice(WorkspaceViewModel owner, int? edition) : ObservableObject
{
    public int? Edition { get; } = edition;

    public string Text => Edition is { } e ? Labels.Edition(e) : Loc.T("Edition.All");

    public string ToolTip => Edition == LibraryEdition.Manuals ? Loc.T("Edition.Manuals.Tip") : Edition is { } e ? Loc.T("Edition.One.Tip", LibraryService.Library?.Editions.FirstOrDefault(x => x.Id == e)?.Date ?? "") : Loc.T("Edition.All.Tip");

    public bool IsSelected
    {
        get => owner.Edition == Edition;
        set { if (value) owner.Edition = Edition; }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsSelected));

    public override string ToString() => Text;
}

/// <summary>A choice of the engine list; null means any.</summary>
public sealed record EngineChoice(string? Engine)
{
    public string Text => Engine ?? Loc.T("Filter.Any");

    public override string ToString() => Text;
}

/// <summary>A choice of the body list (E90, E91…); null means all of the model.</summary>
public sealed record ChassisChoice(string? Chassis)
{
    public string Text => Chassis ?? Loc.T("Filter.Any");

    public override string ToString() => Text;
}

/// <summary>An option in the list of the filter: ticked when the car has it.</summary>
public sealed class EquipmentChoice(WorkspaceViewModel owner, string code, string name) : ObservableObject
{
    public string Code { get; } = code;

    public string Name { get; } = name;

    public bool IsSelected
    {
        get => owner.Filter.Equipment?.Contains(Code) == true;
        set => owner.SetEquipment(Code, value);
    }

    public void Refresh() => OnPropertyChanged(nameof(IsSelected));

    public override string ToString() => $"{Code} {Name}";
}

/// <summary>A line of the search results in the car.</summary>
/// <param name="InText">The name does not have the words: they are somewhere in the drawing or text.</param>
public sealed record SearchResult(WdsNode Node, string Name, string Detail, string Glyph, string Place, bool InText, NeedNote? Need)
{
    public string InTextNote => Loc.T(Node.Kind == DocKind.Diagram ? "Search.InDiagram" : "Search.InPage");

    public override string ToString() => $"{Name} {Detail}".Trim();
}

/// <summary>A picture in the middle of the window, over everything else.</summary>
/// <param name="Node">The document it is from, when that can be opened in a tab.</param>
public sealed record EnlargedPicture(ImageSource Picture, string Title, string Detail, WdsNode? Node)
{
    const double Most = 3;

    /// <summary>The size of the frame, with its title. Beyond three times their size the small pictures only get blurred; one can still zoom in.</summary>
    public double MaxWidth => Math.Max(Picture.Width * Most, 560) + 34;

    public double MaxHeight => Picture.Height * Most + 80;
}

/// <summary>A film that plays over the page; its file is a temporary one.</summary>
public sealed record PlayingFilm(string File, string Title);

/// <summary>The main page: the tree of the chosen car, its documents in tabs and the details of a component.</summary>
public sealed partial class WorkspaceViewModel : PageViewModel
{
    CarCatalog? car;
    int? edition;
    VehicleFilter filter = new();
    string buildMonthText = "", equipmentText = "";
    string query = "";
    IReadOnlyList<SearchResult> results = [];
    CancellationTokenSource? searching;
    TabViewModel? selectedTab, side;
    ComponentViewModel? component;
    EnlargedPicture? enlarged;
    PlayingFilm? film;
    bool showFilter, showLegend, showMarks, isSideActive;
    IReadOnlyList<MarkEntry> marks = [];

    public WorkspaceViewModel() : base("Nav.Diagrams")
    {
        ChooseCarCommand = new RelayCommand(Navigation.GoTo<CarsViewModel>);
        EnlargeCommand = new RelayCommand(p => { if (p is ComponentPicture picture) Enlarge(picture); });
        CloseEnlargedCommand = new RelayCommand(() => Enlarged = null);
        CloseFilmCommand = new RelayCommand(() => Film = null);
        OpenEnlargedCommand = new RelayCommand(() => { if (enlarged?.Node is { } node) OpenNode(node, newTab: true); });
        OpenNodeCommand = new RelayCommand(p => { if (p is WdsNode node) OpenNode(node, newTab: Keyboard.Modifiers == ModifierKeys.Control); });
        CloseTabCommand = new RelayCommand(p => CloseTab(p as TabViewModel ?? ActiveTab));
        CloseComponentCommand = new RelayCommand(() => Component = null);
        CloseWireCommand = new RelayCommand(() => ActiveTab?.SelectWire(null));
        OpenLinkCommand = new RelayCommand(p =>
        {
            if (p is not WdsNode node)
                return;
            // With two panes, the diagram with the component stays where it is
            if (HasSide && Keyboard.Modifiers != ModifierKeys.Control)
                OpenBeside(node);
            else
                OpenNode(node, newTab: Keyboard.Modifiers == ModifierKeys.Control);
        });
        OpenBesideCommand = new RelayCommand(p => { if (p is WdsNode node) OpenBeside(node); });
        ToggleSideCommand = new RelayCommand(ToggleSide);
        CloseSideCommand = new RelayCommand(CloseSide);
        PinListCommand = new RelayCommand(() => { if (component != null) OpenLinkCommand!.Execute(PinListPage.NodeOf(component.Code)); });
        ToggleMarksCommand = new RelayCommand(() => ShowMarks = !ShowMarks);
        OpenMarkCommand = new RelayCommand(p => { if (p is MarkEntry { Node: { } node }) OpenNode(node, newTab: Keyboard.Modifiers == ModifierKeys.Control); });
        UnmarkCommand = new RelayCommand(p => { if (p is MarkEntry { Mark: var m }) MarkService.Set(m.Tree, m.Kind, m.Key, m.Name, !m.IsStarred, m.Note); });
        DeleteMarkCommand = new RelayCommand(p => { if (p is MarkEntry { Mark: var m }) MarkService.Set(m.Tree, m.Kind, m.Key, m.Name, false, ""); });
        MarkService.Changed += _ => UpdateMarks();
        MarkService.ProblemChanged += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(MarkProblem)));
        FollowWireCommand = new RelayCommand(p => { if (p is WdsNode node) FollowWire(node, newTab: Keyboard.Modifiers == ModifierKeys.Control); });
        ToggleLegendCommand = new RelayCommand(() => ShowLegend = !ShowLegend);
        CollapseTreeCommand = new RelayCommand(CollapseTree);
        ClearQueryCommand = new RelayCommand(() => Query = "");
        ToggleFilterCommand = new RelayCommand(() => ShowFilter = !ShowFilter);
        ClearFilterCommand = new RelayCommand(ClearFilter);
        LibraryService.Changed += () =>
        {
            // Another library: what is open belongs to the old one
            string? code = car?.Model.Code;
            CloseCar();
            if (code != null && LibraryService.Library?.Models.FirstOrDefault(m => m.Code == code) is { } model)
                OpenCar(model);
        };
    }

    public ICommand ChooseCarCommand { get; }

    public ICommand EnlargeCommand { get; }

    public ICommand CloseEnlargedCommand { get; }

    public ICommand CloseFilmCommand { get; }

    public ICommand OpenEnlargedCommand { get; }

    public ICommand OpenNodeCommand { get; }

    public ICommand CloseTabCommand { get; }

    public ICommand CloseComponentCommand { get; }

    public ICommand CloseWireCommand { get; }

    public ICommand FollowWireCommand { get; }

    public ICommand ToggleLegendCommand { get; }

    public ICommand CollapseTreeCommand { get; }

    public ICommand ClearQueryCommand { get; }

    public ICommand ClearFilterCommand { get; }

    public ICommand ToggleFilterCommand { get; }

    /// <summary>A document from the details on the right.</summary>
    public ICommand OpenLinkCommand { get; }

    public ICommand OpenBesideCommand { get; }

    public ICommand ToggleSideCommand { get; }

    public ICommand CloseSideCommand { get; }

    /// <summary>The retrofit list of the component in the details.</summary>
    public ICommand PinListCommand { get; }

    public ICommand ToggleMarksCommand { get; }

    public ICommand OpenMarkCommand { get; }

    /// <summary>Takes the star of a line away or gives it back; a note stays.</summary>
    public ICommand UnmarkCommand { get; }

    public ICommand DeleteMarkCommand { get; }

    /// <summary>The tree is to show and select this entry (the view scrolls to it).</summary>
    public event Action<TreeNodeViewModel>? NodeRevealed;

    /// <summary>A document is opened, in the second pane or not; with words that are to be marked in it when they are what it was found by.</summary>
    public event Action<bool, string?>? DocumentOpening;

    // ---- The car -------------------------------------------------------------------------------------------------

    public CarCatalog? Car => car;

    public bool HasCar => car != null;

    public string CarTitle => car == null ? "" : Labels.Series(car.Model.Series);

    public string CarChassis => car == null ? "" : Labels.Chassis(car.Model);

    /// <summary>"3 Series E46 · M54 · 06/2002", for paper.</summary>
    public string CarText => $"{CarTitle} {CarChassis}{(HasFilter || filter.Equipment != null ? $" · {FilterText}" : "")}";

    public string CarPeriod => car == null ? "" : Labels.Period(car.Model);

    public ImageSource? CarPicture { get; private set; }

    /// <summary>Opens the model of a car and tells the filter everything the chassis number says.</summary>
    public void OpenCar(LibraryModel model, VinCar vin)
    {
        OpenCar(model);
        if (car?.Model != model)
            return;
        buildMonthText = $"{vin.BuildMonth:MM}/{vin.BuildMonth:yyyy}";
        // What another car had does not count for this one
        bool isSame = filter.Type == vin.Type && filter.BuildMonth == vin.BuildMonth;
        if (!isSame)
            equipmentText = "";
        SetFilter(new VehicleFilter
        {
            Chassis = [vin.Chassis],
            Engine = car.Engines.Contains(vin.Engine) ? vin.Engine : null,
            BuildMonth = vin.BuildMonth,
            Steering = vin.Steering,
            Type = vin.Type,
            Equipment = isSame ? filter.Equipment : null,
        });
    }

    public void OpenCar(LibraryModel model)
    {
        if (LibraryService.Library is not { } library || car?.Model == model)
            return;
        CloseCar();
        edition = null;
        car = new CarCatalog(library, model, edition);
        CarPicture = Labels.Picture(model.Picture);
        EditionChoices = model.Editions.Count > 1
            ? [new EditionChoice(this, null), .. model.Editions.Select(e => new EditionChoice(this, e))]
            : [];
        LoadFilter();
        RebuildTree();
        OnCarChanged();

        var recent = AppSettings.Current.RecentCars;
        recent.Remove(model.Code);
        recent.Insert(0, model.Code);
        if (recent.Count > 8)
            recent.RemoveRange(8, recent.Count - 8);
        AppSettings.Save();
    }

    void CloseCar()
    {
        car = null;
        CarPicture = null;
        EditionChoices = [];
        CloseSide();
        foreach (var tab in Tabs)
            tab.Close();
        Tabs.Clear();
        SelectedTab = null;
        ShowMarks = false;
        Component = null;
        Enlarged = null;
        Film = null;
        Query = "";
        Roots.Clear();
        OnCarChanged();
    }

    void OnCarChanged()
    {
        foreach (string name in new[] { nameof(Car), nameof(HasCar), nameof(CarTitle), nameof(CarChassis), nameof(CarPeriod), nameof(CarPicture), nameof(EditionChoices), nameof(HasEditions), nameof(Engines), nameof(ChassisChoices), nameof(HasChassisChoices) })
            OnPropertyChanged(name);
        OnFilterChanged(save: false);
        UpdateMarks();
    }

    // ---- The editions --------------------------------------------------------------------------------------------

    public IReadOnlyList<EditionChoice> EditionChoices { get; private set; } = [];

    public bool HasEditions => EditionChoices.Count > 0;

    /// <summary>Null: all editions together.</summary>
    public int? Edition
    {
        get => edition;
        set
        {
            if (car == null || edition == value || LibraryService.Library is not { } library)
                return;
            edition = value;
            car = new CarCatalog(library, car.Model, edition);
            foreach (var choice in EditionChoices)
                choice.Refresh();
            UpdateMarks();
            OnPropertyChanged(nameof(Engines));
            RebuildTree();
            _ = SearchAsync();
            RefreshComponent();
        }
    }

    // ---- The filter ----------------------------------------------------------------------------------------------

    public VehicleFilter Filter => filter;

    public bool ShowFilter
    {
        get => showFilter;
        set => SetProperty(ref showFilter, value);
    }

    public IReadOnlyList<EngineChoice> Engines => [new EngineChoice((string?)null), .. (car?.Engines ?? []).Select(e => new EngineChoice(e))];

    public IReadOnlyList<ChassisChoice> ChassisChoices =>
        car?.Model.Chassis is { Count: > 1 } all ? [new ChassisChoice((string?)null), .. all.Select(c => new ChassisChoice(c))] : [];

    public bool HasChassisChoices => ChassisChoices.Count > 0;

    /// <summary>The one chosen body of the model, or null.</summary>
    string? OwnChassis => car?.Model.Chassis.Count > 1 && filter.Chassis is [var only] ? only : null;

    public ChassisChoice? SelectedChassis
    {
        get => new(OwnChassis);
        set
        {
            if (car != null && value != null && value.Chassis != OwnChassis)
                SetFilter(filter with { Chassis = value.Chassis == null ? car.Model.Chassis : [value.Chassis], Type = null });
        }
    }

    public EngineChoice? SelectedEngine
    {
        get => new(filter.Engine);
        set
        {
            // A list that is being exchanged sends null
            if (value != null && value.Engine != filter.Engine)
                SetFilter(filter with { Engine = value.Engine, Type = null });
        }
    }

    /// <summary>"03/2006"; anything that is not a month does not limit the list.</summary>
    public string BuildMonthText
    {
        get => buildMonthText;
        set
        {
            if (!SetProperty(ref buildMonthText, value))
                return;
            OnPropertyChanged(nameof(IsBuildMonthInvalid));
            var month = ParseMonth(value);
            if (month != filter.BuildMonth)
                SetFilter(filter with { BuildMonth = month });
        }
    }

    public bool IsBuildMonthInvalid => buildMonthText.Trim().Length > 0 && ParseMonth(buildMonthText) == null;

    public bool SteeringAny
    {
        get => filter.Steering == Steering.Unknown;
        set { if (value) SetSteering(Steering.Unknown); }
    }

    public bool SteeringLeft
    {
        get => filter.Steering == Steering.Left;
        set { if (value) SetSteering(Steering.Left); }
    }

    public bool SteeringRight
    {
        get => filter.Steering == Steering.Right;
        set { if (value) SetSteering(Steering.Right); }
    }

    /// <summary>Another car than that of the chassis number.</summary>
    void SetSteering(Steering steering)
    {
        if (steering != filter.Steering)
            SetFilter(filter with { Steering = steering, Type = null });
    }

    // What the car could be ordered with is known from its type, what it really has only from the user

    /// <summary>Some documents depend on the optional equipment, and the library knows it.</summary>
    public bool HasOptions => car?.Options.Count > 0;

    /// <summary>"205 522 609": the codes as they are in the order of the car.</summary>
    public string EquipmentText
    {
        get => equipmentText;
        set
        {
            if (!SetProperty(ref equipmentText, value))
                return;
            var codes = OptionCodes.Parse(value);
            if (!codes.ToHashSet().SetEquals(filter.Equipment ?? new HashSet<string>()))
                SetFilter(filter with { Equipment = codes.Count == 0 ? null : codes.ToHashSet() });
        }
    }

    public void SetEquipment(string code, bool has)
    {
        var codes = OptionCodes.Parse(equipmentText).Where(c => c != code).ToList();
        if (has)
            codes.Add(code);
        codes.Sort(StringComparer.Ordinal);
        equipmentText = string.Join(' ', codes);
        SetFilter(filter with { Equipment = codes.Count == 0 ? null : codes.ToHashSet() });
    }

    /// <summary>The options that make a difference in the diagrams of this car.</summary>
    public IReadOnlyList<EquipmentChoice> EquipmentChoices { get; private set; } = [];

    void UpdateEquipment()
    {
        var library = LibraryService.Library;
        var codes = car == null || library == null ? [] : car.Options.Where(o => !library.IsUnavailable(o, filter)).ToHashSet();
        if (!codes.SetEquals(EquipmentChoices.Select(c => c.Code)))
        {
            EquipmentChoices = codes.Select(c => new EquipmentChoice(this, c, library!.NameOf(NeedKind.Option, c))).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            OnPropertyChanged(nameof(EquipmentChoices));
            return;
        }
        foreach (var choice in EquipmentChoices)
            choice.Refresh();
    }

    public bool KnowsOrderable => LibraryService.Library?.KnowsOptionsOf(filter) == true;

    /// <summary>Hide what is for equipment this type was never sold with.</summary>
    public bool OnlyOrderable
    {
        get => !filter.ShowUnavailable;
        set => SetFilter(filter with { ShowUnavailable = !value });
    }

    public string OrderableText => Loc.T("Filter.Orderable", filter.Type ?? "");

    /// <summary>Why nothing can be hidden by the type, when a chassis number told it.</summary>
    public string? OrderableNote => filter.Type == null || KnowsOrderable || !HasOptions || LibraryService.Library is not { } library ? null
        : library.OptionsOf(filter.Type) is { } options && filter.BuildMonth != null ? Loc.T("Filter.Orderable.Later", filter.Type, $"{options.From % 100:00}/{options.From / 100}") : Loc.T("Filter.Orderable.Unknown", filter.Type);

    public bool HasFilter => OwnChassis != null || filter.Engine != null || filter.BuildMonth != null || filter.Steering != Steering.Unknown;

    public string FilterText
    {
        get
        {
            if (!HasFilter && filter.Equipment == null)
                return Loc.T("Filter.None");
            var parts = new List<string>();
            if (OwnChassis is { } own)
                parts.Add(own);
            if (filter.Engine != null)
                parts.Add(filter.Engine);
            if (filter.BuildMonth is { } month)
                parts.Add($"{month:MM}/{month:yyyy}");
            if (filter.Steering != Steering.Unknown)
                parts.Add(Loc.T(filter.Steering == Steering.Left ? "Filter.Left" : "Filter.Right"));
            if (filter.Equipment != null)
                parts.Add(Loc.T("Filter.Options.Count", filter.Equipment.Count));
            return string.Join(" · ", parts);
        }
    }

    /// <summary>03/2006, 3.2006, 2006-03 and 2006_3 are all understood.</summary>
    internal static DateOnly? ParseMonth(string text)
    {
        var first = MonthFirst().Match(text.Trim());
        var match = first.Success ? first : YearFirst().Match(text.Trim());
        if (!match.Success || !int.TryParse(match.Groups["m"].Value, out int month) || month is < 1 or > 12)
            return null;
        int year = int.Parse(match.Groups["y"].Value);
        return year is >= 1975 and <= 2020 ? new DateOnly(year, month, 1) : null;
    }

    void SetFilter(VehicleFilter value)
    {
        if (value == filter || car == null)
            return;
        filter = value;
        OnFilterChanged(save: true);
        RebuildTree();
        _ = SearchAsync();
        RefreshComponent();
    }

    void ClearFilter()
    {
        buildMonthText = "";
        // The equipment hides nothing, and is a lot to type again
        SetFilter(new VehicleFilter { Chassis = car?.Model.Chassis ?? [], Equipment = filter.Equipment });
        OnFilterChanged(save: true);
    }

    void LoadFilter()
    {
        var saved = AppSettings.Current.CarFilters.GetValueOrDefault(car!.Model.Code);
        var month = saved?.BuildMonth == null ? null : ParseMonth(saved.BuildMonth);
        buildMonthText = month == null ? "" : $"{month:MM}/{month:yyyy}";
        var codes = saved?.Equipment is { Count: > 0 } list ? list.ToHashSet() : null;
        equipmentText = codes == null ? "" : string.Join(' ', codes.Order(StringComparer.Ordinal));
        filter = new VehicleFilter
        {
            Type = saved?.Type,
            Equipment = codes,
            ShowUnavailable = saved?.ShowUnavailable == true,
            Chassis = saved?.Chassis != null && car.Model.Chassis.Contains(saved.Chassis) ? [saved.Chassis] : car.Model.Chassis,
            Engine = saved?.Engine != null && car.Engines.Contains(saved.Engine) ? saved.Engine : null,
            BuildMonth = month,
            Steering = saved?.Steering ?? Steering.Unknown,
        };
    }

    void OnFilterChanged(bool save)
    {
        foreach (string name in new[] { nameof(SelectedChassis), nameof(SelectedEngine), nameof(BuildMonthText), nameof(IsBuildMonthInvalid), nameof(SteeringAny), nameof(SteeringLeft), nameof(SteeringRight), nameof(HasFilter), nameof(FilterText),
            nameof(HasOptions), nameof(EquipmentText), nameof(KnowsOrderable), nameof(OnlyOrderable), nameof(OrderableText), nameof(OrderableNote) })
            OnPropertyChanged(name);
        UpdateEquipment();
        if (!save || car == null)
            return;
        if (HasFilter || filter.Equipment != null)
        {
            AppSettings.Current.CarFilters[car.Model.Code] = new CarFilterData
            {
                Chassis = OwnChassis, Engine = filter.Engine, BuildMonth = filter.BuildMonth?.ToString("yyyy-MM"), Steering = filter.Steering,
                Type = filter.Type, Equipment = filter.Equipment?.Order(StringComparer.Ordinal).ToList(), ShowUnavailable = filter.ShowUnavailable,
            };
        }
        else
            AppSettings.Current.CarFilters.Remove(car.Model.Code);
        AppSettings.Save();
    }

    // ---- The tree ------------------------------------------------------------------------------------------------

    public ObservableCollection<TreeNodeViewModel> Roots { get; } = [];

    /// <summary>Builds the tree again for the filter and edition, and keeps open what was open.</summary>
    void RebuildTree()
    {
        var open = new HashSet<string>();
        Collect(Roots, "");
        Roots.Clear();
        if (car == null)
            return;
        var (current, limits) = (car, filter);
        var visible = new HashSet<WdsNode>();
        Mark(car.Root);
        foreach (var node in car.Root.Children.Where(visible.Contains))
            Roots.Add(new TreeNodeViewModel(node, null, visible, tagOld: edition == null && car.Model.Editions.Count > 1, n => Labels.NoteOf(current, n, limits)));
        // The first level is always open when nothing else is: it only has three or four entries
        if (open.Count == 0 && Roots.FirstOrDefault() is { } first)
            first.IsExpanded = true;
        Restore(Roots, "");

        void Collect(IEnumerable<TreeNodeViewModel> nodes, string path)
        {
            foreach (var n in nodes.Where(n => n.IsExpanded))
            {
                open.Add(path + "\n" + n.Node.Name);
                Collect(n.Children, path + "\n" + n.Node.Name);
            }
        }

        void Restore(IEnumerable<TreeNodeViewModel> nodes, string path)
        {
            foreach (var n in nodes.Where(n => open.Contains(path + "\n" + n.Node.Name)))
            {
                n.IsExpanded = true;
                Restore(n.Children, path + "\n" + n.Node.Name);
            }
        }

        bool Mark(WdsNode folder)
        {
            bool any = false;
            foreach (var child in folder.Children)
            {
                if (child.IsDocument ? car.Applies(child, filter) : (child.Fit == 0 || car.Applies(child, filter)) && Mark(child))
                {
                    visible.Add(child);
                    any = true;
                }
            }
            return any;
        }
    }

    /// <summary>Back to the beginning: no search, and all folders closed.</summary>
    void CollapseTree()
    {
        Query = "";
        Close(Roots);

        static void Close(IEnumerable<TreeNodeViewModel> nodes)
        {
            foreach (var node in nodes.Where(n => n.IsExpanded))
            {
                Close(node.Children);
                node.IsExpanded = false;
            }
        }
    }

    /// <summary>Opens the folders above an entry and selects it.</summary>
    void Reveal(WdsNode node)
    {
        if (car == null)
            return;
        IEnumerable<TreeNodeViewModel> level = Roots;
        TreeNodeViewModel? found = null;
        foreach (var step in car.PathTo(node).Append(node))
        {
            if (found != null)
                found.IsExpanded = true;
            found = level.FirstOrDefault(n => n.Node == step);
            if (found == null)
                return;
            level = found.Children;
        }
        if (found == null)
            return;
        found.IsSelected = true;
        NodeRevealed?.Invoke(found);
    }

    // ---- The search ----------------------------------------------------------------------------------------------

    public string Query
    {
        get => query;
        set
        {
            if (!SetProperty(ref query, value))
                return;
            if (IsSearching)
                ShowMarks = false;
            OnPropertyChanged(nameof(IsSearching));
            OnPropertyChanged(nameof(ShowTree));
            _ = SearchAsync();
        }
    }

    public bool IsSearching => query.Trim().Length >= 2;

    public IReadOnlyList<SearchResult> Results
    {
        get => results;
        private set
        {
            if (SetProperty(ref results, value))
                OnPropertyChanged(nameof(HasNoResults));
        }
    }

    public bool HasNoResults => IsSearching && results.Count == 0;

    async Task SearchAsync()
    {
        searching?.Cancel();
        var cancel = searching = new CancellationTokenSource();
        if (car is not { } current || !IsSearching)
        {
            Results = [];
            return;
        }
        string text = query;
        var limits = filter;
        await Task.Delay(150);
        if (cancel.IsCancellationRequested)
            return;
        var found = await Task.Run(() => current.Search(text, limits).Select(h =>
        {
            // Among hits from everywhere the name says more than the type, so that comes first here
            var (name, detail) = Labels.Entry(h.Node, null);
            string place = string.Join(" › ", current.PathTo(h.Node).TakeLast(2).Select(n => n.Name));
            if (h.Node.IsDocument)
                place = $"{Labels.Kind(h.Node.Kind)} · {place}";
            return new SearchResult(h.Node, name, detail, Labels.Glyph(h.Node), place, h.Kind == HitKind.Text, Labels.NoteOf(current, h.Node, limits));
        }).ToList());
        if (!cancel.IsCancellationRequested)
            Results = found;
    }

    // ---- What the user has marked --------------------------------------------------------------------------------

    /// <summary>The list of the stars and notes takes the place of the tree.</summary>
    public bool ShowMarks
    {
        get => showMarks;
        set
        {
            if (!SetProperty(ref showMarks, value))
                return;
            if (value)
                Query = "";
            OnPropertyChanged(nameof(ShowTree));
        }
    }

    public bool ShowTree => !IsSearching && !showMarks;

    public IReadOnlyList<MarkEntry> Marks
    {
        get => marks;
        private set
        {
            if (SetProperty(ref marks, value))
                OnPropertyChanged(nameof(HasNoMarks));
        }
    }

    public bool HasNoMarks => marks.Count == 0;

    public string? MarkProblem => MarkService.Problem;

    void UpdateMarks()
    {
        OnPropertyChanged(nameof(MarkProblem));
        if (car is not { } current)
        {
            Marks = [];
            return;
        }
        Marks = MarkService.Of(current.Model.TreeCode).Select(mark =>
        {
            var node = mark.Kind == MarkKind.Component ? current.FindComponent(mark.Key).FirstOrDefault() : PinListPage.CodeOf(mark.Key) is { } module ? PinListPage.NodeOf(module) : current.FindDocument(mark.Key);
            if (mark.Kind == MarkKind.Component)
                return new MarkEntry(mark, node, $"{mark.Key} {mark.Name}".Trim(), Loc.T("Mark.Component"), Labels.ComponentGlyph);
            var (title, detail) = node == null ? (mark.Name, "") : Labels.Title(current, node);
            string kind = node == null ? Loc.T("Mark.Missing") : Labels.Kind(node.Kind);
            return new MarkEntry(mark, node, title, detail.Length > 0 ? detail : title.EndsWith(kind, StringComparison.Ordinal) ? "" : kind, Labels.Glyph(node?.Kind ?? DocKind.Other));
        }).OrderByDescending(m => m.IsStarred).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---- Two documents side by side ------------------------------------------------------------------------------

    /// <summary>The document in the second pane; it is not among the tabs.</summary>
    public TabViewModel? Side
    {
        get => side;
        private set
        {
            if (!SetProperty(ref side, value))
                return;
            OnPropertyChanged(nameof(HasSide));
            OnPropertyChanged(nameof(ActiveTab));
        }
    }

    public bool HasSide => side != null;

    /// <summary>The second pane was used last: what is opened next goes there, and the wire on the right is the one of its diagram.</summary>
    public bool IsSideActive
    {
        get => isSideActive && side != null;
        set
        {
            if (isSideActive == value)
                return;
            isSideActive = value;
            OnPropertyChanged(nameof(IsSideActive));
            OnPropertyChanged(nameof(IsMainActive));
            OnPropertyChanged(nameof(ActiveTab));
            OnWireChanged(ActiveTab);
        }
    }

    public bool IsMainActive => HasSide && !IsSideActive;

    public TabViewModel? ActiveTab => IsSideActive ? side : selectedTab;

    public IEnumerable<TabViewModel> AllTabs => side == null ? Tabs : Tabs.Append(side);

    /// <summary>Opens a document next to the one that is in use, which stays.</summary>
    public void OpenBeside(WdsNode node)
    {
        if (car == null || !node.IsDocument || SelectedTab == null)
        {
            OpenNode(node, newTab: false);
            return;
        }
        Enlarged = null;
        if (side == null)
        {
            Side = new TabViewModel(this);
            OnPropertyChanged(nameof(IsMainActive));
        }
        bool toSide = !IsSideActive;
        DocumentOpening?.Invoke(toSide, null);
        (toSide ? side! : SelectedTab).Show(node);
    }

    /// <summary>Something useful comes first into the new pane: what belongs to the component in the details, or the last document of another tab.</summary>
    void ToggleSide()
    {
        if (side != null)
        {
            CloseSide();
            return;
        }
        if (SelectedTab?.Node is not { } current)
            return;
        var node = ShowComponent ? component!.Documents.Select(d => d.Node).Concat(component.Diagrams.Select(d => d.Node)).FirstOrDefault(n => n.DocKey != current.DocKey) : null;
        OpenBeside(node ?? Tabs.LastOrDefault(t => t != SelectedTab && t.Node != null)?.Node ?? current);
    }

    void CloseSide()
    {
        if (side is not { } closing)
            return;
        IsSideActive = false;
        closing.Close();
        Side = null;
        OnPropertyChanged(nameof(IsMainActive));
    }

    // ---- Documents and components --------------------------------------------------------------------------------

    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    public bool HasTabs => Tabs.Count > 0;

    public TabViewModel? SelectedTab
    {
        get => selectedTab;
        set
        {
            if (!SetProperty(ref selectedTab, value))
                return;
            OnPropertyChanged(nameof(HasTabs));
            OnPropertyChanged(nameof(ActiveTab));
            OnWireChanged(ActiveTab);
        }
    }

    public ComponentViewModel? Component
    {
        get => component;
        private set
        {
            if (SetProperty(ref component, value))
            {
                OnPropertyChanged(nameof(HasComponent));
                OnPropertyChanged(nameof(ShowComponent));
                OnPropertyChanged(nameof(ShowWire));
                OnPropertyChanged(nameof(SelectedCode));
            }
        }
    }

    public bool HasComponent => component != null;

    /// <summary>The legend takes the place of the details on the right.</summary>
    public bool ShowComponent => component != null && !showLegend;

    public bool ShowLegend
    {
        get => showLegend;
        set
        {
            if (!SetProperty(ref showLegend, value))
                return;
            OnPropertyChanged(nameof(ShowComponent));
            OnPropertyChanged(nameof(ShowWire));
        }
    }

    public LegendViewModel Legend { get; } = new();

    /// <summary>Marked in the diagrams.</summary>
    public string? SelectedCode => component?.Code;

    /// <summary>The wire that was clicked in the open diagram.</summary>
    public WireViewModel? Wire => ActiveTab?.ShownWire;

    public bool HasWire => Wire != null;

    /// <summary>The details of a component cover it, and it is there again when they are closed.</summary>
    public bool ShowWire => HasWire && component == null && !showLegend;

    internal void OnWireChanged(TabViewModel? tab)
    {
        if (tab != ActiveTab)
            return;
        OnPropertyChanged(nameof(Wire));
        OnPropertyChanged(nameof(HasWire));
        OnPropertyChanged(nameof(ShowWire));
    }

    public void SelectWire(Core.Diagrams.Wire wire)
    {
        ShowLegend = false;
        Component = null;
        if (Wire?.Wire != wire)
            ActiveTab?.SelectWire(wire);
    }

    /// <summary>Opens another diagram the wire is in, with the wire marked there.</summary>
    public void FollowWire(WdsNode node, bool newTab)
    {
        if (Wire is { } wire)
            OpenNode(node, newTab, wire: wire);
    }

    public EnlargedPicture? Enlarged
    {
        get => enlarged;
        set
        {
            if (SetProperty(ref enlarged, value))
                OnPropertyChanged(nameof(HasEnlarged));
        }
    }

    public bool HasEnlarged => enlarged != null;

    // ---- Films ---------------------------------------------------------------------------------------------------

    static readonly string FilmFolder = Path.Combine(Path.GetTempPath(), "BimmerDock", "ESeriesWiring");

    public PlayingFilm? Film
    {
        get => film;
        set
        {
            if (SetProperty(ref film, value))
                OnPropertyChanged(nameof(HasFilm));
        }
    }

    public bool HasFilm => film != null;

    /// <summary>The player needs a file: the film is copied out of the library for as long as it plays.</summary>
    public async Task PlayAsync(string name, string title)
    {
        if (LibraryService.Library is not { } library)
            return;
        string target = Path.Combine(FilmFolder, name);
        try
        {
            bool found = await Task.Run(() =>
            {
                DeleteFilms(except: name);
                Directory.CreateDirectory(FilmFolder);
                return File.Exists(target) || library.ExtractVideo(name, target);
            });
            if (found)
                Film = new PlayingFilm(target, title);
            else
                Log.Warn($"The film {name} is not in the library");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Error($"The film {name} cannot be shown", ex);
        }
    }

    /// <summary>The films that were played; one that is still open stays until the next time.</summary>
    public static void DeleteFilms(string? except = null)
    {
        if (!Directory.Exists(FilmFolder))
            return;
        foreach (string file in Directory.GetFiles(FilmFolder).Where(f => Path.GetFileName(f) != except))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"{file} cannot be deleted yet: {ex.Message}");
            }
        }
    }

    void Enlarge(ComponentPicture picture) =>
        Enlarged = new EnlargedPicture(picture.Picture, $"{component?.Code} {component?.Name}".Trim(),
            string.Join(" · ", new[] { picture.Caption, picture.Detail }.Where(t => t.Length > 0)), picture.Node);

    public void OpenResult(SearchResult result, bool newTab) => OpenNode(result.Node, newTab, result.InText ? query.Trim() : null);

    /// <summary>A document opens in a tab, a component in the details on the right, a folder in the tree.</summary>
    /// <param name="words">To be marked in the document.</param>
    /// <param name="wire">To be followed into the document.</param>
    public void OpenNode(WdsNode node, bool newTab, string? words = null, WireViewModel? wire = null)
    {
        if (car == null)
            return;
        Enlarged = null;
        if (!node.IsDocument)
        {
            if (node.Code != null)
                OpenComponent(node.Code);
            Reveal(node);
            return;
        }
        if (newTab || SelectedTab == null)
        {
            IsSideActive = false;
            DocumentOpening?.Invoke(false, words);
            var tab = new TabViewModel(this);
            Tabs.Add(tab);
            SelectedTab = tab;
        }
        else
            DocumentOpening?.Invoke(IsSideActive, words);
        if (wire != null)
            ActiveTab!.Follow(node, wire);
        else
            ActiveTab!.Show(node);
        Reveal(node);
    }

    public void OpenEntry(LibraryEntry entry)
    {
        if (entry.DocKey != null)
        {
            if (car?.FindDocument(entry.DocKey) is { } document)
                OpenNode(document, newTab: false);
        }
        else if (entry.Code != null && car?.FindComponent(entry.Code).FirstOrDefault() is { } folder)
        {
            OpenNode(folder, newTab: false);
        }
    }

    public void OpenComponent(string code)
    {
        if (car == null)
            return;
        ShowLegend = false;
        Component = new ComponentViewModel(car, code, filter);
    }

    /// <summary>The same component for another filter, edition or language.</summary>
    void RefreshComponent()
    {
        if (car != null && component != null)
            Component = new ComponentViewModel(car, component.Code, filter);
        foreach (var tab in AllTabs)
            tab.RefreshForFilter();
    }

    /// <summary>A code in a diagram or text was clicked; with Ctrl its first document opens in a new tab.</summary>
    public void OpenCode(string code, bool newTab)
    {
        OpenComponent(code);
        if (newTab && component?.FirstDocument is { } node)
            OpenNode(node, newTab: true);
    }

    void CloseTab(TabViewModel? tab)
    {
        if (tab == null)
            return;
        int index = Tabs.IndexOf(tab);
        if (tab == side)
        {
            CloseSide();
            return;
        }
        tab.Close();
        Tabs.Remove(tab);
        if (SelectedTab == tab || SelectedTab == null)
            SelectedTab = Tabs.ElementAtOrDefault(Math.Min(index, Tabs.Count - 1));
        OnPropertyChanged(nameof(HasTabs));
        // The second pane has nothing to be beside of
        if (Tabs.Count == 0)
            CloseSide();
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (car == null)
            return;
        EditionChoices = EditionChoices.Select(c => new EditionChoice(this, c.Edition)).ToList();
        OnCarChanged();
        RebuildTree();
        _ = SearchAsync();
        RefreshComponent();
        foreach (var tab in AllTabs)
            tab.Refresh();
    }

    [GeneratedRegex(@"^(?<m>\d{1,2})[/._ -]+(?<y>\d{4})$")]
    private static partial Regex MonthFirst();

    [GeneratedRegex(@"^(?<y>\d{4})[/._ -]+(?<m>\d{1,2})\.?$")]
    private static partial Regex YearFirst();
}

/// <summary>An entry of the tree; its children are made when it is opened.</summary>
public sealed class TreeNodeViewModel : ObservableObject
{
    readonly HashSet<WdsNode> visible;
    readonly bool tagOld;
    readonly Func<WdsNode, NeedNote?> noteOf;
    IReadOnlyList<TreeNodeViewModel>? children;
    bool isExpanded, isSelected;

    public TreeNodeViewModel(WdsNode node, TreeNodeViewModel? parent, HashSet<WdsNode> visible, bool tagOld, Func<WdsNode, NeedNote?> noteOf)
    {
        this.visible = visible;
        this.noteOf = noteOf;
        this.tagOld = tagOld;
        Node = node;
        (Name, Detail) = Labels.Entry(node, parent?.Node);
        // What is true for the whole folder is not said again for what is in it
        own = noteOf(node);
        Need = own != null && own.Text == parent?.own?.Text ? null : own;
        // The tag says what only an older WDS has, or only ISTA
        int newest = LibraryService.Library?.Editions.FirstOrDefault(e => !e.IsIsta && !e.IsManuals)?.Id ?? LibraryEdition.Ista;
        Tag = tagOld && node.Edition > 0 && node.Edition != newest && node.Edition != LibraryEdition.Manuals && parent?.Tag == null ? Labels.Edition(node.Edition) : null;
    }

    readonly NeedNote? own;

    public WdsNode Node { get; }

    public string Name { get; }

    public string Detail { get; }

    /// <summary>What the car must have for it, or null.</summary>
    public NeedNote? Need { get; }

    public string Glyph => Labels.Glyph(Node);

    public string KindText => Node.IsDocument ? Labels.Kind(Node.Kind) : "";

    public string ToolTip => Node.IsDocument ? $"{KindText}\n{Node.Name}" : Node.Name;

    public string? Tag { get; }

    public string? TagTip => Tag == null ? null : Loc.T("Tree.Tag", Tag);

    public IReadOnlyList<TreeNodeViewModel> Children =>
        children ??= Node.Children.Where(visible.Contains).Select(c => new TreeNodeViewModel(c, this, visible, tagOld, noteOf)).ToList();

    public bool IsExpanded
    {
        get => isExpanded;
        set => SetProperty(ref isExpanded, value);
    }

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    public override string ToString() => Name;
}
