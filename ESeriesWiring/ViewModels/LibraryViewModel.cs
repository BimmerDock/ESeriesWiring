using System.Collections.ObjectModel;
using System.Windows.Input;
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

/// <summary>What is in the library, and reading WDS folders into it. Shown in the settings.</summary>
public sealed class LibraryViewModel : PageViewModel
{
    /// <summary>Both known editions need about 840 MB; the old library stays until the new one is complete.</summary>
    const long NeededPerEdition = 700_000_000;

    bool isScanning, isBuilding, isImportOpen;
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
        StartCommand = new AsyncRelayCommand(BuildAsync, () => !IsBuilding && Sources.Any(s => s.IsSelected));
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
            Editions = library.Editions.Select(e => new EditionRow($"WDS v{e.Version}", Loc.T("Library.Edition", e.Date, library.Models.Count(m => m.Editions.Contains(e.Id))))).ToList();
            var (documents, images) = library.Count();
            Summary = Loc.T("Library.Summary", documents.ToString("N0", Loc.Instance.Culture), images.ToString("N0", Loc.Instance.Culture), (new FileInfo(library.FilePath).Length / 1e6).ToString("N0", Loc.Instance.Culture));
            Problems = library.Problems().Select(p => $"v{p.Edition}  {p.File}: " + p.Message switch
            {
                "missing" => Loc.T("Library.Problem.Missing"),
                "truncated" => Loc.T("Library.Problem.Truncated"),
                _ => p.Message,
            }).ToList();
        }
        foreach (string name in new[] { nameof(HasLibrary), nameof(ShowImport), nameof(LibraryPath), nameof(LibraryError), nameof(Editions), nameof(Summary), nameof(Problems), nameof(HasProblems), nameof(ProblemsTitle) })
            OnPropertyChanged(name);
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

    async Task BuildAsync()
    {
        var chosen = Sources.Where(s => s.IsSelected).Select(s => s.Source).ToList();
        string target = LibraryService.CurrentPath;
        var present = LibraryService.Library?.Editions.Select(e => e.Id).ToList() ?? [];
        // New editions are added to what is there; one that is there already means: build it all again
        bool keep = present.Count > 0 && !chosen.Any(s => present.Contains(s.Edition));
        if (!keep && present.Except(chosen.Select(s => s.Edition)).Any()
            && System.Windows.MessageBox.Show(Loc.T("Import.ReplaceQuestion"), Loc.T("App.Name"), System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.OK)
            return;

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
            long needed = NeededPerEdition * chosen.Count + (keep ? new FileInfo(target).Length : 0);
            if (drive.AvailableFreeSpace < needed)
            {
                Show(Loc.T("Import.NoSpace", drive.Name, (needed / 1e9).ToString("N1", Loc.Instance.Culture)), error: true);
                return;
            }
            Log.Info($"Reading {string.Join(", ", chosen.Select(s => "v" + s.Version))} into {target}, keep: {keep}");
            WiringLibrary.ReleaseFiles();
            var result = await Task.Run(() => LibraryBuilder.Build(target, chosen, keep, report, token), token);
            Log.Info($"Library built: {result.Documents} documents, {result.Images} pictures, {result.Problems.Count} problems, {result.Duration:mm\\:ss}");
            isImportOpen = false;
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
