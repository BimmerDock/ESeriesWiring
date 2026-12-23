using System.Windows.Input;
using System.Windows.Media;
using BimmerDock.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>A car on the start page.</summary>
public sealed class CarCard(LibraryModel model, bool showEditions)
{
    public LibraryModel Model { get; } = model;

    public string Title => Labels.Series(Model.Series);

    public string Chassis => Labels.Chassis(Model);

    public string Subtitle => Labels.Period(Model) is { Length: > 0 } period ? $"{Title}, {period}" : Title;

    public ImageSource? Picture { get; } = Labels.Picture(model.Picture);

    /// <summary>"v15" when not every edition knows the car.</summary>
    public string EditionText { get; } = showEditions ? string.Join(" + ", model.Editions.Select(Labels.Edition)) : "";

    // Screen readers read the card by this name
    public override string ToString() => $"{Chassis} {Subtitle}";
}

/// <summary>A hit of the search across all cars, with the cars it is for.</summary>
public sealed record CarsHit(string Name, string Detail, string Glyph, string KindText, IReadOnlyList<CarsHitTarget> Cars);

public sealed record CarsHitTarget(LibraryModel Model, LibraryEntry Entry)
{
    public string Text => string.Join(" ", Model.Chassis);

    public string ToolTip => $"{Labels.Series(Model.Series)} {Labels.Period(Model)}".Trim();

    public override string ToString() => Text;
}

/// <summary>The car a chassis number belongs to, or why there is none (then <paramref name="Car"/> or <paramref name="Model"/> is null).</summary>
public sealed record VinResult(VinCar? Car, LibraryModel? Model, string Title, string Text, string Note)
{
    public ImageSource? Picture { get; } = Labels.Picture(Model?.Picture);

    public bool CanOpen => Car != null && Model != null;

    public override string ToString() => $"{Title}, {Text}";
}

/// <summary>The start page: choose the car by its picture, or search in all cars at once.</summary>
public sealed class CarsViewModel : PageViewModel
{
    const int MaxHits = 150;

    readonly WorkspaceViewModel workspace;
    string query = "";
    IReadOnlyList<CarsHit> hits = [];
    VinResult? vin;
    CancellationTokenSource? searching;

    public CarsViewModel(WorkspaceViewModel workspace) : base("Nav.Cars")
    {
        this.workspace = workspace;
        OpenCommand = new RelayCommand(p => { if (p is CarCard card) Open(card.Model); });
        OpenHitCommand = new RelayCommand(p => { if (p is CarsHitTarget target) OpenHit(target); });
        OpenVinCommand = new RelayCommand(() =>
        {
            if (Vin is { Car: { } car, Model: { } model })
            {
                workspace.OpenCar(model, car);
                Navigation.GoTo<WorkspaceViewModel>();
            }
        });
        ImportCommand = new RelayCommand(Navigation.GoTo<SettingsViewModel>);
        ClearCommand = new RelayCommand(() => Query = "");
        LibraryService.Changed += Reload;
        Reload();
    }

    public bool HasLibrary => LibraryService.Library != null;

    /// <summary>Why the library that was there cannot be opened.</summary>
    public string? LibraryError => LibraryService.Error;

    public IReadOnlyList<CarCard> Cars { get; private set; } = [];

    public IReadOnlyList<CarCard> Recent { get; private set; } = [];

    public bool HasRecent => Recent.Count > 0;

    public bool IsSearching => query.Trim().Length >= 2;

    public string Query
    {
        get => query;
        set
        {
            if (!SetProperty(ref query, value))
                return;
            OnPropertyChanged(nameof(IsSearching));
            _ = SearchAsync();
        }
    }

    public IReadOnlyList<CarsHit> Hits
    {
        get => hits;
        private set
        {
            if (SetProperty(ref hits, value))
                OnPropertyChanged(nameof(HitsText));
        }
    }

    /// <summary>What the search text is as a chassis number; null when it is none.</summary>
    public VinResult? Vin
    {
        get => vin;
        private set
        {
            if (SetProperty(ref vin, value))
                OnPropertyChanged(nameof(HitsText));
        }
    }

    public string SearchHint => Loc.T(LibraryService.Library?.HasVins == true ? "Cars.Search.WithVin" : "Cars.Search");

    public string HitsText => vin != null && hits.Count == 0 ? "" : hits.Count == 0 ? Loc.T("Cars.Search.None") : hits.Count >= MaxHits ? Loc.T("Cars.Search.Many", MaxHits) : Loc.T("Cars.Search.Count", hits.Count);

    public ICommand OpenCommand { get; }

    public ICommand OpenHitCommand { get; }

    public ICommand OpenVinCommand { get; }

    public ICommand ImportCommand { get; }

    public ICommand ClearCommand { get; }

    public override void OnNavigatedTo() => UpdateRecent();

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        Reload();
    }

    void Reload()
    {
        var library = LibraryService.Library;
        Cars = library?.Models.OrderBy(m => m.Series, StringComparer.Ordinal).ThenBy(m => m.Chassis.FirstOrDefault(), StringComparer.Ordinal).ThenBy(m => m.From)
            .Select(m => new CarCard(m, m.Editions.Count(IsNoManual) < library.Editions.Count(e => !e.IsManuals))).ToList() ?? [];
        OnPropertyChanged(nameof(HasLibrary));
        OnPropertyChanged(nameof(SearchHint));
        OnPropertyChanged(nameof(LibraryError));
        OnPropertyChanged(nameof(Cars));
        UpdateRecent();
        _ = SearchAsync();

        // The manuals only have the old cars: that is no reason to write the editions on all others
        static bool IsNoManual(int edition) => edition != LibraryEdition.Manuals;
    }

    void UpdateRecent()
    {
        Recent = AppSettings.Current.RecentCars.Select(code => Cars.FirstOrDefault(c => c.Model.Code == code)).OfType<CarCard>().Take(4).ToList();
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(HasRecent));
    }

    void Open(LibraryModel model)
    {
        workspace.OpenCar(model);
        Navigation.GoTo<WorkspaceViewModel>();
    }

    void OpenHit(CarsHitTarget target)
    {
        workspace.OpenCar(target.Model);
        workspace.OpenEntry(target.Entry);
        Navigation.GoTo<WorkspaceViewModel>();
    }

    async Task SearchAsync()
    {
        searching?.Cancel();
        var cancel = searching = new CancellationTokenSource();
        if (LibraryService.Library is not { } library || !IsSearching)
        {
            (Hits, Vin) = ([], null);
            return;
        }
        string text = query;
        // Until the new results are there: Enter must not open the car of another number
        Vin = null;
        // Wait for a pause in typing
        await Task.Delay(180);
        if (cancel.IsCancellationRequested)
            return;
        var (found, car) = await Task.Run(() =>
        {
            var found = Find(library, text);
            return (found, FindVin(library, text, found.Count > 0));
        });
        if (!cancel.IsCancellationRequested)
            (Hits, Vin) = (found, car);
    }

    /// <param name="isOther">Something else was found: then a text of seven characters is hardly a mistyped chassis number.</param>
    static VinResult? FindVin(WiringLibrary library, string text, bool isOther)
    {
        if (BimmerDock.Ista.Vin.Parse(text) is not { } number)
            return null;
        bool isShort = number.Length < BimmerDock.Ista.Vin.Length;
        if (library.FindCar(number) is not { } car)
        {
            return isShort && isOther ? null
                : !library.HasVins ? new VinResult(null, null, Loc.T("Cars.Vin.NoData"), Loc.T("Cars.Vin.NoData.Text"), "")
                : new VinResult(null, null, Loc.T("Cars.Vin.Unknown"), Loc.T("Cars.Vin.Unknown.Text"), "");
        }
        var details = new List<string> { Loc.T("Cars.Vin.Built", $"{car.BuildMonth:MM}/{car.BuildMonth:yyyy}") };
        if (car.Steering != Steering.Unknown)
            details.Add(Loc.T(car.Steering == Steering.Left ? "Filter.Left" : "Filter.Right"));
        if (car.IsAutomatic is { } automatic)
            details.Add(Loc.T(automatic ? "Cars.Vin.Automatic" : "Cars.Vin.Manual"));
        details.Add(Loc.T("Cars.Vin.Type", car.Type));
        var model = library.ModelOf(car);
        return new VinResult(car, model, string.Join(" · ", new[] { car.Chassis, car.Name, car.Engine }.Where(t => t.Length > 0)), string.Join(" · ", details),
            model == null ? Loc.T("Cars.Vin.NoModel", car.Chassis) : isShort ? Loc.T("Cars.Vin.Short") : "");
    }

    static List<CarsHit> Find(WiringLibrary library, string text)
    {
        var models = library.Models.ToLookup(m => m.TreeCode);
        return library.SearchEntries(text)
            .GroupBy(e => (e.Code, e.Kind, e.Name)).Take(MaxHits)
            .Select(group =>
            {
                var entry = group.First();
                var node = new Core.Wds.WdsNode { Name = entry.Name, Code = entry.Code, DocKey = entry.DocKey, Kind = entry.Kind };
                var (name, detail) = Labels.Entry(node, null);
                // Several models share a tree: only those the conditions in the name allow
                var cars = group.DistinctBy(e => e.TreeCode).SelectMany(e => models[e.TreeCode].Select(m => new CarsHitTarget(m, e)))
                    .Where(c => library.Applies(c.Model.TreeCode, entry.Name, c.Entry.Fit, new VehicleFilter { Chassis = c.Model.Chassis })).ToList();
                return new CarsHit(name, detail, Labels.Glyph(node), entry.DocKey == null ? Loc.T("Kind.Component") : Labels.Kind(entry.Kind), cars);
            }).Where(h => h.Cars.Count > 0).ToList();
    }
}
