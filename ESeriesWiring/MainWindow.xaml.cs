using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using ESeriesWiring.Services;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring;

public partial class MainWindow : Window
{
    readonly MainViewModel viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = viewModel;

        // Size and position from the last session, limited to what the current screens offer
        WindowPlacement.Apply(this, AppSettings.Current.Window);
        SourceInitialized += (_, _) => WindowPlacement.EnsureOnScreen(this);
        SizeChanged += (_, _) => viewModel.AvailableWidth = ActualWidth;
        // The two navigation lists share one selection: the list without the page must show nothing selected
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.Selected))
                return;
            foreach (var list in new[] { TopNav, BottomNav })
            {
                if (!list.Items.Contains(viewModel.Selected))
                    list.SelectedIndex = -1;
            }
        };
        Loaded += async (_, _) =>
        {
            viewModel.AvailableWidth = ActualWidth;
            await viewModel.CheckForUpdateAsync();
        };
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.F1 || e.Handled)
            return;
        Navigation.GoTo<HelpViewModel>();
        e.Handled = true;
    }

    /// <summary>The back and forward buttons of the mouse.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (viewModel.IsWorkspaceOpen && e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2)
        {
            viewModel.Workspace.ActiveTab?.Go(e.ChangedButton == MouseButton.XButton1 ? -1 : 1);
            e.Handled = true;
        }
        base.OnPreviewMouseDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        AppSettings.Current.Window = WindowPlacement.Capture(this);
        AppSettings.Save();
        MarkService.Save();
        base.OnClosing(e);
    }
}
