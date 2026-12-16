using System.Windows;
using System.Windows.Threading;
using ESeriesWiring.Localization;
using ESeriesWiring.Services;

namespace ESeriesWiring;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (!SingleInstance.Claim())
        {
            Shutdown();
            return;
        }
        Log.Start();
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };

        AppSettings.Load();
        Loc.Instance.SetLanguage(AppSettings.Current.EffectiveLanguage);
        ApplyTheme(AppSettings.Current.Theme);
        LibraryService.OpenCurrent();

        base.OnStartup(e);

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
        SingleInstance.ShowRequested += () => Dispatcher.BeginInvoke(main.BringToFront);
    }

    public static void ApplyTheme(ThemeChoice theme)
    {
        Current.ThemeMode = theme switch
        {
            ThemeChoice.Light => ThemeMode.Light,
            ThemeChoice.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
    }

    bool showingError;

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Handled)
            return;
        e.Handled = true;
        Log.Error("Unhandled UI exception", e.Exception);
        // A fault that comes back with every redraw must not bury the user in message boxes: one at a time, the log has them all
        if (showingError)
            return;
        showingError = true;
        try
        {
            MessageBox.Show(Loc.T("Error.Unexpected", e.Exception.Message, Log.CurrentFile), Loc.T("Error.Title"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            showingError = false;
        }
    }
}
