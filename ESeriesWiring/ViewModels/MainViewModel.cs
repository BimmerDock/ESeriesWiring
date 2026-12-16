using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>Lets a page open another one (e.g. the cars page opens the diagrams).</summary>
public static class Navigation
{
    public static event Action<Type>? Requested;

    public static void GoTo<T>() where T : PageViewModel => Requested?.Invoke(typeof(T));
}

public sealed class MainViewModel : ObservableObject
{
    /// <summary>Below this window width the navigation pane shows icons only.</summary>
    const double CompactBelowWidth = 1000;

    /// <summary>The diagrams need the room themselves.</summary>
    const double CompactBelowWidthForDiagrams = 1700;

    NavItem selected;
    PageViewModel currentPage;
    bool navigationExpanded = AppSettings.Current.NavigationExpanded;
    double availableWidth = double.MaxValue;
    UpdateInfo? update;

    public MainViewModel()
    {
        Workspace = new WorkspaceViewModel();
        var cars = new CarsViewModel(Workspace);
        TopItems =
        [
            new NavItem("Nav.Cars", "", cars),
            new NavItem("Nav.Diagrams", "", Workspace),
        ];
        BottomItems =
        [
            new NavItem("Nav.Help", "\uE897", new HelpViewModel(Workspace.Legend)),
            new NavItem("Nav.Settings", "", new SettingsViewModel()),
            new NavItem("Nav.About", "", new AboutViewModel()),
        ];
        selected = TopItems[0];
        currentPage = cars;
        Navigation.Requested += page =>
        {
            if (TopItems.Concat(BottomItems).FirstOrDefault(i => i.Page.GetType() == page) is { } item)
                Selected = item;
        };
        // The first library is there: the cars are what comes next
        bool hadLibrary = LibraryService.Library != null;
        LibraryService.Changed += () =>
        {
            bool isFirst = !hadLibrary && LibraryService.Library != null;
            hadLibrary = LibraryService.Library != null;
            if (isFirst && CurrentPage is SettingsViewModel)
                Navigation.GoTo<CarsViewModel>();
        };

        ToggleNavigationCommand = new RelayCommand(() =>
        {
            NavigationExpanded = !NavigationExpanded;
            AppSettings.Current.NavigationExpanded = NavigationExpanded;
        });
        DownloadUpdateCommand = new RelayCommand(() => { if (update != null) OpenUrl(update.Url); });
        DismissUpdateCommand = new RelayCommand(() => Update = null);
        OpenUrlCommand = new RelayCommand(p => { if (p is string url) OpenUrl(url); });

        Loc.Instance.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(UpdateText));
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(IsHungarian));
        };
    }

    public WorkspaceViewModel Workspace { get; }

    public IReadOnlyList<NavItem> TopItems { get; }

    public IReadOnlyList<NavItem> BottomItems { get; }

    /// <summary>The selected navigation entry. Null is ignored: the two lists share one selection.</summary>
    public NavItem? Selected
    {
        get => selected;
        set
        {
            if (value == null || !SetProperty(ref selected, value))
                return;
            CurrentPage = value.Page;
        }
    }

    public PageViewModel CurrentPage
    {
        get => currentPage;
        private set
        {
            if (!SetProperty(ref currentPage, value))
                return;
            OnPropertyChanged(nameof(IsWorkspaceOpen));
            OnNavigationLayoutChanged();
            value.OnNavigatedTo();
        }
    }

    public bool IsWorkspaceOpen => currentPage == Workspace;

    public bool NavigationExpanded
    {
        get => navigationExpanded;
        set
        {
            if (SetProperty(ref navigationExpanded, value))
                OnNavigationLayoutChanged();
        }
    }

    /// <summary>Set by the window when its size changes.</summary>
    public double AvailableWidth
    {
        get => availableWidth;
        set
        {
            bool labels = ShowNavigationLabels;
            availableWidth = value;
            if (labels != ShowNavigationLabels)
                OnNavigationLayoutChanged();
        }
    }

    public bool ShowNavigationLabels =>
        navigationExpanded && availableWidth >= (currentPage is WorkspaceViewModel ? CompactBelowWidthForDiagrams : CompactBelowWidth);

    public double NavigationWidth => ShowNavigationLabels ? 232 : 56;

    public bool IsEnglish
    {
        get => Loc.Instance.Language == AppLanguage.English;
        set { if (value) SettingsViewModel.SetLanguage(AppLanguage.English); }
    }

    public bool IsHungarian
    {
        get => Loc.Instance.Language == AppLanguage.Hungarian;
        set { if (value) SettingsViewModel.SetLanguage(AppLanguage.Hungarian); }
    }

    public UpdateInfo? Update
    {
        get => update;
        private set
        {
            if (SetProperty(ref update, value))
            {
                OnPropertyChanged(nameof(HasUpdate));
                OnPropertyChanged(nameof(UpdateText));
            }
        }
    }

    public bool HasUpdate => update != null;

    public string UpdateText => update == null ? "" : Loc.T("Update.Available", update.Version.ToString(3), AppInfo.VersionText);

    public string VersionText => $"v{AppInfo.VersionText}";

    public string WebsiteUrl => AppInfo.WebsiteUrl;

    public ICommand ToggleNavigationCommand { get; }

    public ICommand DownloadUpdateCommand { get; }

    public ICommand DismissUpdateCommand { get; }

    public ICommand OpenUrlCommand { get; }

    public async Task CheckForUpdateAsync() => Update = await UpdateChecker.CheckAsync();

    void OnNavigationLayoutChanged()
    {
        OnPropertyChanged(nameof(ShowNavigationLabels));
        OnPropertyChanged(nameof(NavigationWidth));
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warn($"Could not open {url}: {ex.Message}");
        }
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(Loc.T("Error.OpenFolder", folder), Loc.T("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
