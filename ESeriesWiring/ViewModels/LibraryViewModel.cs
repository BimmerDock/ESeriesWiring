using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using BimmerDock.Ista;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Manuals;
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

/// <summary>What is in the library, and reading WDS folders, ISTA and PDF manuals into it. Shown in the settings.</summary>
public sealed class LibraryViewModel : PageViewModel
{
    /// <summary>Both known editions need about 840 MB; the old library stays until the new one is complete.</summary>
    const long NeededPerEdition = 700_000_000, NeededForIsta = 800_000_000, NeededForManuals = 2_200_000_000;

    bool isScanning, isBuilding, isImportOpen, isIstaOpen, isManualsOpen, hasNoWds, hasLookedAround;
    IstaSource? ista;
    ManualSource? manuals;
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
        OpenManualsCommand = new RelayCommand(() =>
        {
            isManualsOpen = true;
            RefreshManuals();
        });
        ChooseManualsCommand = new RelayCommand(ChooseManuals, () => !IsBuilding && !IsScanning);
        StartManualsCommand = new AsyncRelayCommand(() => BuildAsync([], null, manuals), () => !IsBuilding && manuals != null);
        CancelCommand = new RelayCommand(() => cancel?.Cancel(), () => IsBuilding);
        SaveCommand = new RelayCommand(Save, () => !IsBuilding && HasLibrary);
        LoadCommand = new RelayCommand(ChooseFile, () => !IsBuilding);
        LoadFoundCommand = new AsyncRelayCommand(() => found == null ? Task.CompletedTask : LoadAsync(found.Path), () => !IsBuilding && found != null);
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

    public ICommand OpenManualsCommand { get; }

    public ICommand ChooseManualsCommand { get; }

    public ICommand StartManualsCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand LoadCommand { get; }

    public ICommand LoadFoundCommand { get; }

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

    // ---- To and from another PC ----------------------------------------------------------------------------------

    /// <summary>A library file that lies about on a PC that has none yet.</summary>
    LibraryFileInfo? found;

    public bool HasFound => !HasLibrary && found != null;

    public string FoundTitle => found == null ? "" : Describe(found);

    public string FoundPath => found?.Path ?? "";

    /// <summary>"ISTA 4.59.40, WDS v15, WDS v12 · 1 321 MB · 2026. 12. 19."</summary>
    static string Describe(LibraryFileInfo file) =>
        $"{string.Join(", ", file.Editions.Select(NameOf))} · {Megabytes(file.Size)} MB · {file.Written.ToString("d", Loc.Instance.Culture)}";

    static string NameOf(LibraryEdition edition) => edition.IsIsta ? $"ISTA {edition.Version}" : edition.IsManuals ? Loc.T("Manuals.Name", edition.Version) : $"WDS v{edition.Version}";

    static string Megabytes(long bytes) => (bytes / 1e6).ToString("N0", Loc.Instance.Culture);

    /// <summary>Looks beside the app, where downloads land, and on the USB sticks.</summary>
    async Task FindFileAsync()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = new[] { Path.GetDirectoryName(Environment.ProcessPath) ?? "", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(home, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }
            .Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).Select(d => d.RootDirectory.FullName)).Where(f => f.Length > 0).ToList();
        try
        {
            found = (await Task.Run(() => LibraryFile.Find(folders))).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A stick that was pulled out: the file can still be chosen
            Log.Error("Looking for library files failed", ex);
        }
        RefreshFound();
    }

    void RefreshFound()
    {
        foreach (string name in new[] { nameof(HasFound), nameof(FoundTitle), nameof(FoundPath) })
            OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    static string FileFilter => $"{Loc.T("Library.FileType")} (*{LibraryFile.Extension})|*{LibraryFile.Extension}";

    void Save()
    {
        var dialog = new SaveFileDialog { Title = Loc.T("Library.Save"), Filter = FileFilter, FileName = "ESeriesWiring" + LibraryFile.Extension };
        if (dialog.ShowDialog() == true)
            _ = SaveAsync(dialog.FileName);
    }

    internal async Task SaveAsync(string target)
    {
        if (IsSame(target, LibraryService.CurrentPath))
            Show(Loc.T("Library.Load.Same"), error: true);
        else if (await CopyAsync(LibraryService.CurrentPath, target, "Library.Save.Failed"))
            Show(Loc.T("Library.Save.Done", target), error: false);
    }

    void ChooseFile()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Library.Load"), Filter = FileFilter };
        if (dialog.ShowDialog() == true)
            _ = LoadAsync(dialog.FileName);
    }

    /// <summary>Takes over a library file. The one that is there is only replaced by a complete one, and after asking.</summary>
    internal async Task LoadAsync(string source, bool ask = true)
    {
        Message = null;
        if (IsSame(source, LibraryService.CurrentPath))
        {
            Show(Loc.T("Library.Load.Same"), error: true);
            return;
        }
        if (ask && LibraryService.Library is { } old)
        {
            try
            {
                var file = await Task.Run(() => LibraryFile.Inspect(source));
                string now = $"{string.Join(", ", old.Editions.Select(NameOf))} · {Megabytes(new FileInfo(old.FilePath).Length)} MB";
                if (MessageBox.Show(Loc.T("Library.Load.Replace", now, Describe(file)), Loc.T("Library.Load"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    return;
            }
            catch (Exception ex) when (IsFileProblem(ex))
            {
                Show(Loc.T("Library.Load.Failed", Reason(ex)), error: true);
                return;
            }
        }
        // It may be the one at the usual place, when another one was opened from elsewhere
        if (!IsSame(source, LibraryService.DefaultPath) && !await CopyAsync(source, LibraryService.DefaultPath, "Library.Load.Failed"))
            return;
        isImportOpen = isIstaOpen = isManualsOpen = false;
        found = null;
        LibraryService.OpenDefault();
        RefreshFound();
        if (HasLibrary)
            Show(Loc.T("Library.Load.Done"), error: false);
    }

    static bool IsSame(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    static bool IsFileProblem(Exception ex) => ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException or LibraryFormatException;

    static string Reason(Exception ex) => ex switch
    {
        LibraryFormatException format => Loc.T(format.IsNewer ? "Library.Error.Newer" : "Library.Load.NotOurs"),
        InvalidDataException => Loc.T("Library.Load.Incomplete"),
        _ => ex.Message,
    };

    async Task<bool> CopyAsync(string source, string target, string failed)
    {
        IsBuilding = true;
        Message = null;
        Progress = 0;
        ProgressText = "";
        cancel = new CancellationTokenSource();
        var token = cancel.Token;
        var report = new Progress<(long Done, long Total)>(p =>
        {
            Progress = p.Done * 100.0 / p.Total;
            ProgressText = Loc.T("Library.Copying", Megabytes(p.Done), Megabytes(p.Total));
        });
        try
        {
            long needed = new FileInfo(source).Length;
            // Network folders have no drive to ask
            if (Path.GetPathRoot(Path.GetFullPath(target)) is { } root && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root) is { IsReady: true } drive && drive.AvailableFreeSpace < needed)
            {
                Show(Loc.T("Library.NoSpace", drive.Name, Megabytes(needed)), error: true);
                return false;
            }
            Log.Info($"Copying the library {source} to {target}");
            await Task.Run(() =>
            {
                MarkService.Save();
                LibraryFile.Copy(source, target, report, token);
            }, token);
            return true;
        }
        catch (OperationCanceledException)
        {
            Show(Loc.T("Library.Cancelled"), error: false);
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            Log.Error("The library could not be copied", ex);
            Show(Loc.T(failed, Reason(ex)), error: true);
        }
        finally
        {
            IsBuilding = false;
            cancel = null;
        }
        return false;
    }

    // ---- Reading in ----------------------------------------------------------------------------------------------

    public ObservableCollection<SourceChoice> Sources { get; } = [];

    /// <summary>Once there is a library, reading in again is only shown on request.</summary>
    public bool ShowImport => !HasLibrary || isImportOpen;

    public bool HasSources => Sources.Count > 0;

    /// <summary>The drives were searched without being asked, and have no WDS: that is no mistake of the user.</summary>
    public bool HasNoWds
    {
        get => hasNoWds;
        private set => SetProperty(ref hasNoWds, value);
    }

    public bool HasWds => LibraryService.Library?.Editions.Any(e => !e.IsIsta && !e.IsManuals) == true;

    public string ReadWdsText => Loc.T(HasWds ? "Library.ReadAgain" : "Library.ReadWds");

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

    /// <summary>What there is to read in on this PC.</summary>
    async Task LookAroundAsync()
    {
        hasLookedAround = true;
        var drives = FixedDrives();
        await ScanAsync(drives, depth: 3, quiet: true);
        if (ista == null && !IsBuilding)
            await ScanIstaAsync(drives, quiet: true);
    }

    async Task ScanIstaAsync(IReadOnlyList<string> folders, bool quiet = false)
    {
        IsScanning = true;
        Message = null;
        try
        {
            var found = await Task.Run(() => IstaSource.Best(folders.SelectMany(f => IstaSource.Find(f, 3))));
            if (found.Count > 0)
                ista = found[0];
            else if (!quiet)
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

    // ---- The PDF manuals -----------------------------------------------------------------------------------------

    LibraryEdition? ManualsInLibrary => LibraryService.Library?.Editions.FirstOrDefault(e => e.IsManuals);

    public bool HasManuals => ManualsInLibrary != null;

    public string ManualsDone => ManualsInLibrary is { } edition ? Loc.T("Manuals.Done", edition.Version) : "";

    /// <summary>Once they are in the library, reading them in again is only shown on request.</summary>
    public bool ShowManualsImport => !HasManuals || isManualsOpen;

    public bool HasManualsSource => manuals != null;

    public string ManualsTitle => manuals == null ? "" : Loc.T(manuals.Discs.Count == 0 ? "Manuals.Found.Books" : manuals.Books.Count == 0 ? "Manuals.Found.Discs" : "Manuals.Found", manuals.Books.Count, manuals.Discs.Count);

    public string ManualsFolder => manuals?.Root ?? "";

    void RefreshManuals()
    {
        foreach (string name in new[] { nameof(HasManuals), nameof(ManualsDone), nameof(ShowManualsImport), nameof(HasManualsSource), nameof(ManualsTitle), nameof(ManualsFolder) })
            OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    void ChooseManuals()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Manuals.Choose") };
        if (dialog.ShowDialog() == true)
            _ = ScanManualsAsync(dialog.FolderName);
    }

    internal async Task ScanManualsAsync(string folder)
    {
        IsScanning = true;
        Message = null;
        try
        {
            var found = await Task.Run(() => ManualSource.Find(folder));
            if (!found.IsEmpty)
                manuals = found;
            else
                Show(Loc.T("Manuals.NothingFound"), error: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(ex.Message, error: true);
        }
        finally
        {
            IsScanning = false;
            RefreshManuals();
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
        if (!HasLibrary && !hasLookedAround && !IsScanning && !IsBuilding)
            _ = LookAroundAsync();
        if (!HasLibrary && found == null && !IsBuilding)
            _ = FindFileAsync();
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
            Editions = library.Editions.Select(e => new EditionRow(NameOf(e), Loc.T(e.IsManuals ? "Library.Edition.Manuals" : "Library.Edition", e.Date, library.Models.Count(m => m.Editions.Contains(e.Id))))).ToList();
            var (documents, images) = library.Count();
            Summary = Loc.T("Library.Summary", documents.ToString("N0", Loc.Instance.Culture), images.ToString("N0", Loc.Instance.Culture), Megabytes(new FileInfo(library.FilePath).Length));
            Problems = library.Problems().Select(p => $"{Labels.Edition(p.Edition)}  {p.File}: " + p.Message switch
            {
                "missing" => Loc.T("Library.Problem.Missing"),
                "truncated" => Loc.T("Library.Problem.Truncated"),
                _ => p.Message,
            }).ToList();
        }
        foreach (string name in new[] { nameof(HasLibrary), nameof(HasWds), nameof(ReadWdsText), nameof(ShowImport), nameof(LibraryPath), nameof(LibraryError), nameof(Editions), nameof(Summary), nameof(Problems), nameof(HasProblems), nameof(ProblemsTitle) })
            OnPropertyChanged(name);
        RefreshIsta();
        RefreshManuals();
        RefreshFound();
    }

    internal static IReadOnlyList<string> FixedDrives() =>
        DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom).Select(d => d.RootDirectory.FullName).ToList();

    void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Import.Choose") };
        if (dialog.ShowDialog() == true)
            _ = ScanAsync([dialog.FolderName], depth: 3);
    }

    async Task ScanAsync(IReadOnlyList<string> folders, int depth, bool quiet = false)
    {
        IsScanning = true;
        HasNoWds = false;
        Message = null;
        try
        {
            var found = await Task.Run(() => WdsSource.Best(folders.SelectMany(f => WdsSource.Find(f, depth))));
            // What was found before stays: the editions can be in different places
            SetSources(found.Concat(Sources.Select(s => s.Source)).DistinctBy(s => s.Edition).OrderByDescending(s => s.Edition).ToList());
            if (found.Count == 0 && quiet)
                HasNoWds = Sources.Count == 0;
            else if (found.Count == 0)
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

    async Task BuildAsync(IReadOnlyList<WdsSource> chosen, IstaSource? chosenIsta, ManualSource? chosenManuals = null)
    {
        ManualImport? manualImport = null;
        if (chosenManuals != null)
        {
            if (ManualReader.TryCreate() is not { } reader)
            {
                Show(Loc.T("Manuals.NoRecognition"), error: true);
                return;
            }
            manualImport = new ManualImport(chosenManuals, reader);
        }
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
            long needed = NeededPerEdition * chosen.Count + (chosenIsta == null ? 0 : NeededForIsta) + (chosenManuals == null ? 0 : NeededForManuals) + (keep ? new FileInfo(target).Length : 0);
            if (drive.AvailableFreeSpace < needed)
            {
                Show(Loc.T("Import.NoSpace", drive.Name, (needed / 1e9).ToString("N1", Loc.Instance.Culture)), error: true);
                return;
            }
            Log.Info($"Reading {string.Join(", ", [.. chosen.Select(s => "v" + s.Version), .. chosenIsta == null ? Array.Empty<string>() : ["ISTA " + chosenIsta.Version], .. chosenManuals == null ? Array.Empty<string>() : [$"{chosenManuals.Books.Count} PDF books, {chosenManuals.Discs.Count} CDs"]])} into {target}, keep: {keep}");
            MarkService.Save();
            WiringLibrary.ReleaseFiles();
            var result = await Task.Run(() => LibraryBuilder.Build(target, chosen, chosenIsta, keep, report, token, manualImport), token);
            Log.Info($"Library built: {result.Documents} documents, {result.Images} pictures, {result.Problems.Count} problems, {result.Duration:mm\\:ss}");
            isImportOpen = isIstaOpen = isManualsOpen = false;
            if (chosenIsta != null)
                ista = null;
            if (chosenManuals != null)
                manuals = null;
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
        BuildPhase.Pages => p.Done == 0 ? Loc.T("Import.Phase.Pages.Start") : Loc.T("Import.Phase.Pages", p.Done.ToString("N0", Loc.Instance.Culture)),
        BuildPhase.Storing => Loc.T("Import.Phase.Storing", p.Done + 1, p.Total),
        _ => Loc.T("Import.Phase.Index"),
    };

    void Show(string text, bool error)
    {
        MessageIsError = error;
        Message = text;
    }
}
