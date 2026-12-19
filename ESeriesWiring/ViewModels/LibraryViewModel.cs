using System.Collections.ObjectModel;
using System.Windows.Input;
using ESeriesWiring.Core.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace ESeriesWiring.ViewModels;

/// <summary>A WDS that was found and can be read in.</summary>
public sealed class SourceChoice(WdsSource source, bool alreadyThere) : ObservableObject
{
    bool isSelected = source.IsComplete;

    public WdsSource Source { get; } = source;

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    public string Title => $"WDS v{Source.Version} ({Source.Date})";

    public string Folder => Source.Root;

    public string Note => 
        !Source.IsComplete ? Loc.T("Import.Incomplete") :
        !Source.HasEnglish ? Loc.T("Import.NoEnglish", Source.Language) :
        alreadyThere ? Loc.T("Import.AlreadyThere") : "";

    public override string ToString() => Title;
}

public sealed record EditionRow(string Title, string Detail);

/// <summary>What is in the library, and reading WDS folders and ISTA into it. Shown in the settings.</summary>
public sealed class LibraryViewModel : PageViewModel
{
    /// <summary>Both known editions need about 840 MB; the old library stays until the new one is complete.</summary>
    const long NeededPerEdition = 700_000_000, NeededForIsta = 800_000_000;

    bool isScanning, isBuilding, isImportOpen, isIstaOpen;
    IstaSource? ista;
    double progress;
    string progressText = "";
    string? message;
    bool messageIsError;
    CancellationTokenSource? cancel;

    public LibraryViewModel() : base("Nav.Library")
    {
        OpenImportCommand = new RelayCommand(() =>
        {
            isImportOpen = true;
            OnPropertyChanged(nameof(ShowImport));
            if (Sources.Count == 0 && !IsScanning)
                _ = ScanAsync(FixedDrives(), depth: 3);
        });
        ChooseFolderCommand = new RelayCommand(ChooseFolder, () => !IsBuilding && !IsScanning);
        ScanCommand = new AsyncRelayCommand(() => ScanAsync(FixedDrives(), depth: 3), () => !IsBuilding && !IsScanning);
        StartCommand = new AsyncRelayCommand(() => BuildAsync(Sources.Where(s => s.IsSelected).Select(s => s.Source).ToList(), null), () => !IsBuilding && Sources.Any(s => s.IsSelected));
        OpenIstaCommand = new RelayCommand(() =>
        {
            isIstaOpen = true;
            RefreshIsta();
        });
        ChooseIstaCommand = new RelayCommand(ChooseIsta, () => !IsBuilding && !IsScanning);
        ScanIstaCommand = new AsyncRelayCommand(() => ScanIstaAsync(FixedDrives()), () => !IsBuilding && !IsScanning);
        StartIstaCommand = new AsyncRelayCommand(() => BuildAsync([], ista), () => !IsBuilding && ista?.IsComplete == true);
        CancelCommand = new RelayCommand(() => cancel?.Cancel(), () => IsBuilding);
        OpenLibraryCommand = new RelayCommand(OpenLibrary, () => !IsBuilding);
        OpenFolderCommand = new RelayCommand(() => MainViewModel.OpenFolder(Path.GetDirectoryName(LibraryService.CurrentPath)!));
        LibraryService.Changed += Refresh;
        Refresh();
    }

    public ICommand OpenImportCommand { get; }

    public ICommand ChooseFolderCommand { get; }

    public ICommand ScanCommand { get; }

    public ICommand StartCommand { get; }

    public ICommand OpenIstaCommand { get; }

    public ICommand ChooseIstaCommand { get; }

    public ICommand ScanIstaCommand { get; }

    public ICommand StartIstaCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand OpenLibraryCommand { get; }

    public ICommand OpenFolderCommand { get; }

    // ---- What is there -------------------------------------------------------------------------------------------

    public bool HasLibrary => LibraryService.Library != null;

    public string LibraryPath => LibraryService.CurrentPath;

    public string? LibraryError => LibraryService.Error;

    public IReadOnlyList<EditionRow> Editions { get; private set; } = [];

    public string Summary { get; private set; } = "";

    public IReadOnlyList<string> Problems { get; private set; } = [];

    public bool HasProblems => Problems.Count > 0;

    public string ProblemsTitle => Loc.T("Library.Problems", Problems.Count);

    // ---- Reading in ----------------------------------------------------------------------------------------------

    public ObservableCollection<SourceChoice> Sources { get; } = [];

    /// <summary>Once there is a library, reading in again is only shown on request.</summary>
    public bool ShowImport => !HasLibrary || isImportOpen;

    public bool HasSources => Sources.Count > 0;

    // ---- ISTA ----------------------------------------------------------------------------------------------------

    LibraryEdition? IstaInLibrary => LibraryService.Library?.Editions.FirstOrDefault(e => e.IsIsta);

    public bool HasIsta => IstaInLibrary != null;

    public string IstaDone => IstaInLibrary is { } edition ? Loc.T("Ista.Done", edition.Version, edition.Date) : "";

    /// <summary>Once it is in the library, reading it in again is only shown on request.</summary>
    public bool ShowIstaImport => !HasIsta || isIstaOpen;

    public bool HasIstaSource => ista != null;

    public string IstaTitle => ista == null ? "" : $"BMW ISTA {ista.Version} ({ista.Date})";

    public string IstaFolder => ista?.Root ?? "";

    public string IstaNote => ista is { IsComplete: false } ? Loc.T("Ista.Incomplete", string.Join(", ", ista.Missing)) : "";

    void RefreshIsta()
    {
        foreach (string name in new[] { nameof(HasIsta), nameof(IstaDone), nameof(ShowIstaImport), nameof(HasIstaSource), nameof(IstaTitle), nameof(IstaFolder), nameof(IstaNote) })
            OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    void ChooseIsta()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Ista.Choose") };
        if (dialog.ShowDialog() == true)
            _ = ScanIstaAsync([dialog.FolderName]);
    }

    async Task ScanIstaAsync(IReadOnlyList<string> folders)
    {
        IsScanning = true;
        Message = null;
        try
        {
            var found = await Task.Run(() => IstaSource.Best(folders.SelectMany(f => IstaSource.Find(f, 3))));
            if (found.Count > 0)
                ista = found[0];
            else
                Show(Loc.T("Ista.NothingFound"), error: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(ex.Message, error: true);
        }
        finally
        {
            IsScanning = false;
            RefreshIsta();
        }
    }

    public bool IsScanning
    {
        get => isScanning;
        private set => SetProperty(ref isScanning, value);
    }

    public bool IsBuilding
    {
        get => isBuilding;
        private set
        {
            if (SetProperty(ref isBuilding, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    public double Progress
    {
        get => progress;
        private set => SetProperty(ref progress, value);
    }

    public string ProgressText
    {
        get => progressText;
        private set => SetProperty(ref progressText, value);
    }

    /// <summary>The result of the last action.</summary>
    public string? Message
    {
        get => message;
        private set => SetProperty(ref message, value);
    }

    public bool MessageIsError
    {
        get => messageIsError;
        private set => SetProperty(ref messageIsError, value);
    }

    public override void OnNavigatedTo()
    {
        // Nothing there yet: save the user from looking for the folder
        if (!HasLibrary && Sources.Count == 0 && !IsScanning && !IsBuilding)
            _ = ScanAsync(FixedDrives(), depth: 3);
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        Message = null;
        Refresh();
        var sources = Sources.Select(s => s.Source).ToList();
        SetSources(sources);
    }

    void Refresh()
    {
        Editions = [];
        Summary = "";
        Problems = [];
        if (LibraryService.Library is { } library)
        {
            Editions = library.Editions.Select(e => new EditionRow(e.IsIsta ? $"ISTA {e.Version}" : $"WDS v{e.Version}", Loc.T("Library.Edition", e.Date, library.Models.Count(m => m.Editions.Contains(e.Id))))).ToList();
            var (documents, images) = library.Count();
            Summary = Loc.T("Library.Summary", documents.ToString("N0", Loc.Instance.Culture), images.ToString("N0", Loc.Instance.Culture), (new FileInfo(library.FilePath).Length / 1e6).ToString("N0", Loc.Instance.Culture));
            Problems = library.Problems().Select(p => $"{Labels.Edition(p.Edition)}  {p.File}: " + p.Message switch
            {
                "missing" => Loc.T("Library.Problem.Missing"),
                "truncated" => Loc.T("Library.Problem.Truncated"),
                _ => p.Message,
            }).ToList();
        }
        foreach (string name in new[] { nameof(HasLibrary), nameof(ShowImport), nameof(LibraryPath), nameof(LibraryError), nameof(Editions), nameof(Summary), nameof(Problems), nameof(HasProblems), nameof(ProblemsTitle) })
            OnPropertyChanged(name);
        RefreshIsta();
    }

    internal static IReadOnlyList<string> FixedDrives() =>
        DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom).Select(d => d.RootDirectory.FullName).ToList();

    void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Import.Choose") };
        if (dialog.ShowDialog() == true)
            _ = ScanAsync([dialog.FolderName], depth: 3);
    }

    async Task ScanAsync(IReadOnlyList<string> folders, int depth)
    {
        IsScanning = true;
        Message = null;
        try
        {
            var found = await Task.Run(() => WdsSource.Best(folders.SelectMany(f => WdsSource.Find(f, depth))));
            // What was found before stays: the editions can be in different places
            SetSources(found.Concat(Sources.Select(s => s.Source)).DistinctBy(s => s.Edition).OrderByDescending(s => s.Edition).ToList());
            if (found.Count == 0)
                Show(Loc.T("Import.NothingFound"), error: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(ex.Message, error: true);
        }
        finally
        {
            IsScanning = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    void SetSources(IReadOnlyList<WdsSource> sources)
    {
        Sources.Clear();
        foreach (var source in sources)
            Sources.Add(new SourceChoice(source, LibraryService.Library?.Editions.Any(e => e.Id == source.Edition) == true));
        OnPropertyChanged(nameof(HasSources));
    }

    async Task BuildAsync(IReadOnlyList<WdsSource> chosen, IstaSource? chosenIsta)
    {
        string target = LibraryService.CurrentPath;
        // What is there stays; an edition that is read in again is exchanged
        bool keep = HasLibrary;

        IsBuilding = true;
        Message = null;
        Progress = 0;
        ProgressText = "";
        cancel = new CancellationTokenSource();
        var token = cancel.Token;
        var report = new Progress<BuildProgress>(p =>
        {
            Progress = p.Fraction * 100;
            ProgressText = Describe(p);
        });
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target))!);
            long needed = NeededPerEdition * chosen.Count + (chosenIsta == null ? 0 : NeededForIsta) + (keep ? new FileInfo(target).Length : 0);
            if (drive.AvailableFreeSpace < needed)
            {
                Show(Loc.T("Import.NoSpace", drive.Name, (needed / 1e9).ToString("N1", Loc.Instance.Culture)), error: true);
                return;
            }
            Log.Info($"Reading {string.Join(", ", [.. chosen.Select(s => "v" + s.Version), .. chosenIsta == null ? Array.Empty<string>() : ["ISTA " + chosenIsta.Version]])} into {target}, keep: {keep}");
            WiringLibrary.ReleaseFiles();
            var result = await Task.Run(() => LibraryBuilder.Build(target, chosen, chosenIsta, keep, report, token), token);
            Log.Info($"Library built: {result.Documents} documents, {result.Images} pictures, {result.Problems.Count} problems, {result.Duration:mm\\:ss}");
            isImportOpen = isIstaOpen = false;
            if (chosenIsta != null)
                ista = null;
            LibraryService.OpenCurrent();
            Sources.Clear();
            OnPropertyChanged(nameof(HasSources));
            Show(Loc.T("Import.Done", $"{(int)result.Duration.TotalMinutes}:{result.Duration.Seconds:00}"), error: false);
        }
        catch (OperationCanceledException)
        {
            Show(Loc.T("Import.Cancelled"), error: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException or System.Xml.XmlException)
        {
            Log.Error("The library could not be built", ex);
            Show(Loc.T("Import.Failed", ex.Message), error: true);
        }
        finally
        {
            IsBuilding = false;
            cancel = null;
        }
    }

    static string Describe(BuildProgress p) => p.Phase switch
    {
        BuildPhase.Models => Loc.T("Import.Phase.Models", p.Version),
        BuildPhase.Diagrams => Loc.T("Import.Phase.Diagrams", p.Version, p.Done.ToString("N0", Loc.Instance.Culture), p.Total.ToString("N0", Loc.Instance.Culture)),
        BuildPhase.Documents => Loc.T("Import.Phase.Documents", p.Version, p.Done.ToString("N0", Loc.Instance.Culture), p.Total.ToString("N0", Loc.Instance.Culture)),
        BuildPhase.Images => Loc.T("Import.Phase.Images", p.Version, p.Done.ToString("N0", Loc.Instance.Culture), p.Total.ToString("N0", Loc.Instance.Culture)),
        BuildPhase.Films => Loc.T("Import.Phase.Films", p.Version, p.Done + 1, p.Total),
        _ => Loc.T("Import.Phase.Index"),
    };

    void OpenLibrary()
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T("Library.OpenOther"),
            Filter = $"{Loc.T("Library.FileType")} (*{LibraryService.FileExtension})|*{LibraryService.FileExtension}",
        };
        if (dialog.ShowDialog() != true)
            return;
        LibraryService.Open(dialog.FileName);
        Message = null;
    }

    void Show(string text, bool error)
    {
        MessageIsError = error;
        Message = text;
    }
}
