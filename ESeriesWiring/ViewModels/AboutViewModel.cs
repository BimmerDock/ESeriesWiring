using System.Windows.Input;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

public sealed class AboutViewModel : PageViewModel
{
    public AboutViewModel() : base("Nav.About")
    {
        OpenWebsiteCommand = new RelayCommand(() => MainViewModel.OpenUrl(AppInfo.WebsiteUrl));
        OpenSourceCommand = new RelayCommand(() => MainViewModel.OpenUrl(AppInfo.RepositoryUrl));
        OpenLogsCommand = new RelayCommand(() => MainViewModel.OpenFolder(Log.Folder));
    }

    public string VersionText => $"v{AppInfo.VersionText}";

    public ICommand OpenWebsiteCommand { get; }

    public ICommand OpenSourceCommand { get; }

    public ICommand OpenLogsCommand { get; }
}
