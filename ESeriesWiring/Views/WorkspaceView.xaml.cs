using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ESeriesWiring.Controls;
using ESeriesWiring.Services;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring.Views;

public partial class WorkspaceView : UserControl
{
    WorkspaceViewModel? viewModel;

    public WorkspaceView()
    {
        InitializeComponent();
        WireToggle.Click += (_, _) =>
        {
            AppSettings.Current.WireColours = WireToggle.IsChecked == true;
            AppSettings.Save();
        };
        FindBox.Submitted += step => DiagramBox.NextMatch(step);
        DiagramBox.ZoomChanged += ShowZoom;
        PictureBox.ZoomChanged += ShowZoom;
        EnlargedBox.ZoomChanged += () => EnlargedZoomText.Text = Percent(EnlargedBox.Magnification);
        // Like the drawings, a page begins at its normal size
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.DocumentProperty, typeof(FlowDocumentScrollViewer)).AddValueChanged(PageBox, (_, _) =>
        {
            PageBox.Zoom = 100;
            ShowZoom();
        });
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.ZoomProperty, typeof(FlowDocumentScrollViewer)).AddValueChanged(PageBox, (_, _) => ShowZoom());
        DataContextChanged += (_, _) => Attach(DataContext as WorkspaceViewModel);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                return;
            // The settings page may have changed these
            WireToggle.IsChecked = AppSettings.Current.WireColours;
            DiagramBox.AlwaysLight = AppSettings.Current.LightDiagrams;
            // So that the shortcuts work right away
            Dispatcher.BeginInvoke(Search.FocusBox, System.Windows.Threading.DispatcherPriority.Input);
        };
    }

    void Attach(WorkspaceViewModel? value)
    {
        if (viewModel == value)
            return;
        if (viewModel != null)
        {
            viewModel.NodeRevealed -= OnNodeRevealed;
            viewModel.DocumentOpening -= OnDocumentOpening;
        }
        viewModel = value;
        if (viewModel != null)
        {
            viewModel.NodeRevealed += OnNodeRevealed;
            viewModel.DocumentOpening += OnDocumentOpening;
        }
    }

    string? suggestion;

    /// <summary>What a drawing was found by is marked in it; that ends with the next one, unlike what was typed above the drawing.</summary>
    void OnDocumentOpening(string? words)
    {
        if (words != null)
            FindBox.Text = suggestion = words;
        else if (suggestion != null && FindBox.Text == suggestion)
            FindBox.Text = "";
        if (words == null)
            suggestion = null;
    }

    // ---- The tree ------------------------------------------------------------------------------------------------

    static T? Above<T>(object? source) where T : DependencyObject
    {
        var element = source as DependencyObject;
        while (element != null && element is not T)
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as T;
    }

    static TreeNodeViewModel? NodeAt(object source) =>
        Above<ToggleButton>(source) != null || Above<ScrollBar>(source) != null ? null : Above<TreeViewItem>(source)?.DataContext as TreeNodeViewModel;

    void OnTreeClick(object sender, MouseButtonEventArgs e)
    {
        if (NodeAt(e.OriginalSource) is { } node)
            Activate(node, Keyboard.Modifiers == ModifierKeys.Control);
    }

    void OnTreeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && NodeAt(e.OriginalSource) is { Node.IsDocument: true } node)
            Activate(node, newTab: true);
    }

    void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Tree.SelectedItem is not TreeNodeViewModel node)
            return;
        Activate(node, Keyboard.Modifiers == ModifierKeys.Control);
        e.Handled = true;
    }

    /// <summary>A click opens a document; a folder opens or closes, and a component shows its details as well.</summary>
    void Activate(TreeNodeViewModel node, bool newTab)
    {
        if (node.Node.IsDocument)
        {
            viewModel?.OpenNode(node.Node, newTab);
            return;
        }
        node.IsExpanded = !node.IsExpanded;
        if (node.IsExpanded && node.Node.Code != null)
            viewModel?.OpenComponent(node.Node.Code);
    }

    /// <summary>Scrolls to an entry. The tree only has elements for what is visible, so the way down is made step by step.</summary>
    void OnNodeRevealed(TreeNodeViewModel target) => Dispatcher.BeginInvoke(() =>
    {
        if (viewModel == null || !Tree.IsVisible)
            return;
        var path = FindPath(viewModel.Roots, target);
        ItemsControl level = Tree;
        for (int i = 0; i < path.Count; i++)
        {
            level.ApplyTemplate();
            if (level.ItemContainerGenerator.ContainerFromItem(path[i]) is not TreeViewItem container)
            {
                level.UpdateLayout();
                FindPanel(level)?.BringIndexIntoViewPublic(level.Items.IndexOf(path[i]));
                level.UpdateLayout();
                container = (level.ItemContainerGenerator.ContainerFromItem(path[i]) as TreeViewItem)!;
                if (container == null)
                    return;
            }
            if (i == path.Count - 1)
            {
                // Only the line itself, and not its far end: otherwise the tree jumps sideways
                container.BringIntoView(new Rect(0, 0, 40, 28));
                return;
            }
            level = container;
        }
    }, System.Windows.Threading.DispatcherPriority.Background);

    static List<TreeNodeViewModel> FindPath(IEnumerable<TreeNodeViewModel> level, TreeNodeViewModel target)
    {
        foreach (var node in level)
        {
            if (node == target)
                return [node];
            if (node.IsExpanded && FindPath(node.Children, target) is { Count: > 0 } below)
                return [node, .. below];
        }
        return [];
    }

    static VirtualizingPanel? FindPanel(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is VirtualizingPanel panel)
                return panel;
            if (FindPanel(child) is { } below)
                return below;
        }
        return null;
    }

    // ---- Results, links, tabs ------------------------------------------------------------------------------------

    void OnResultClick(object sender, MouseButtonEventArgs e)
    {
        if (Above<ListBoxItem>(e.OriginalSource)?.DataContext is SearchResult result)
            viewModel?.OpenResult(result, Keyboard.Modifiers == ModifierKeys.Control);
    }

    void OnResultMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && Above<ListBoxItem>(e.OriginalSource)?.DataContext is SearchResult result)
            viewModel?.OpenResult(result, newTab: true);
    }

    void OnResultKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ResultList.SelectedItem is SearchResult result)
            viewModel?.OpenResult(result, Keyboard.Modifiers == ModifierKeys.Control);
    }

    void OnLinkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
            return;
        if ((sender as Button)?.CommandParameter is Core.Wds.WdsNode node)
            viewModel?.OpenNode(node, newTab: true);
        else if ((sender as Button)?.CommandParameter is ComponentPicture picture)
            viewModel?.OpenNode(picture.Node, newTab: true);
    }

    void OnTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && (sender as ListBoxItem)?.DataContext is TabViewModel tab)
            viewModel?.CloseTabCommand.Execute(tab);
    }

    /// <summary>The open tab must be in sight, also when there are more than fit.</summary>
    void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabList.SelectedItem is { } tab)
            Dispatcher.BeginInvoke(() => TabList.ScrollIntoView(tab), System.Windows.Threading.DispatcherPriority.Background);
    }

    void OnTabsWheel(object sender, MouseWheelEventArgs e)
    {
        if (FindScroll(TabList) is { } scroll)
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta / 120.0);
        e.Handled = true;

        static ScrollViewer? FindScroll(DependencyObject parent) => parent as ScrollViewer
            ?? Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => FindScroll(VisualTreeHelper.GetChild(parent, i))).FirstOrDefault(s => s != null);
    }

    // ---- The document --------------------------------------------------------------------------------------------

    void OnCodeClicked(object? sender, CodeClickedEventArgs e) => viewModel?.OpenCode(e.Code, e.NewTab);

    ZoomView ActiveView => viewModel?.SelectedTab?.IsPicture == true ? PictureBox : DiagramBox;

    bool IsPage => viewModel?.SelectedTab?.IsPage == true;

    static string Percent(double magnification) => $"{magnification * 100:0} %";

    void ShowZoom() => ZoomText.Text = IsPage ? Percent(PageBox.Zoom / 100) : Percent(ActiveView.Magnification);

    void OnZoomIn(object sender, RoutedEventArgs e)
    {
        if (IsPage)
            PageBox.IncreaseZoom();
        else
            ActiveView.ZoomIn();
    }

    /// <summary>Where the title would have no room next to them, the tools go below it.</summary>
    void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 620;
        Grid.SetColumnSpan(TitleBox, narrow ? 2 : 1);
        Grid.SetRow(ToolBox, narrow ? 1 : 0);
        Grid.SetColumn(ToolBox, narrow ? 0 : 2);
        Grid.SetColumnSpan(ToolBox, narrow ? 3 : 1);
        ToolBox.Margin = new Thickness(0, narrow ? 6 : 0, 0, 0);
        FindBox.Width = narrow ? 110 : 170;
    }

    void OnZoomOut(object sender, RoutedEventArgs e)
    {
        if (IsPage)
            PageBox.DecreaseZoom();
        else
            ActiveView.ZoomOut();
    }

    void OnFit(object sender, RoutedEventArgs e)
    {
        if (IsPage)
            PageBox.Zoom = 100;
        else
            ActiveView.Fit();
    }

    // ---- The enlarged picture ------------------------------------------------------------------------------------

    void OnEnlargedZoomIn(object sender, RoutedEventArgs e) => EnlargedBox.ZoomIn();

    void OnEnlargedZoomOut(object sender, RoutedEventArgs e) => EnlargedBox.ZoomOut();

    void OnEnlargedFit(object sender, RoutedEventArgs e) => EnlargedBox.Fit();

    /// <summary>A click beside the picture closes it.</summary>
    void OnShadeMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == sender)
            viewModel?.CloseEnlargedCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>The keys for the zoom are meant for the picture as soon as it is there.</summary>
    void OnEnlargedVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (EnlargedBox.IsVisible)
            Dispatcher.BeginInvoke(EnlargedBox.Focus, System.Windows.Threading.DispatcherPriority.Input);
    }

    void OnPrint(object sender, RoutedEventArgs e) => Print();

    void Print()
    {
        if (viewModel?.SelectedTab is not { } tab)
            return;
        string title = $"{viewModel.CarTitle} {viewModel.CarChassis} – {tab.Title}" + (tab.Detail.Length > 0 ? $" ({tab.Detail})" : "");
        try
        {
            if (tab.Diagram is { } diagram)
                Printer.Print(diagram, title, WireToggle.IsChecked == true);
            else if (tab.Picture is { } picture)
                Printer.Print(picture, title);
            else if (tab.Page is { } page)
                Printer.Print(page, title);
        }
        catch (Exception ex) when (ex is System.Printing.PrintSystemException or InvalidOperationException)
        {
            Log.Error("Printing failed", ex);
            MessageBox.Show(Localization.Loc.T("Error.Print", ex.Message), Localization.Loc.T("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (viewModel == null)
            return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (viewModel.HasEnlarged)
        {
            if (key != Key.Escape)
                return;
            viewModel.CloseEnlargedCommand.Execute(null);
            e.Handled = true;
            return;
        }
        switch (Keyboard.Modifiers, key)
        {
            case (ModifierKeys.Control, Key.K):
                Search.FocusBox();
                break;
            case (ModifierKeys.Control, Key.F):
                if (viewModel.SelectedTab?.IsPage == true)
                    PageBox.Find();
                else if (viewModel.SelectedTab?.IsDiagram == true)
                    FindBox.FocusBox();
                else
                    Search.FocusBox();
                break;
            case (ModifierKeys.Control, Key.W or Key.F4):
                viewModel.CloseTabCommand.Execute(null);
                break;
            case (ModifierKeys.Control, Key.P):
                Print();
                break;
            case (ModifierKeys.Alt, Key.Left):
                viewModel.SelectedTab?.Go(-1);
                break;
            case (ModifierKeys.Alt, Key.Right):
                viewModel.SelectedTab?.Go(1);
                break;
            case (ModifierKeys.None, Key.Escape) when viewModel.HasComponent && Keyboard.FocusedElement is not TextBox:
                viewModel.CloseComponentCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
