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
    /// <summary>Its width before the tree was hidden; null while it is shown.</summary>
    GridLength? treeWidth;
    /// <summary>The tree gave its room to the panel on the right and comes back when that closes.</summary>
    bool treeMadeRoom;
    /// <summary>The setting the button for painted wires began with.</summary>
    bool? paintSetting;

    public WorkspaceView()
    {
        InitializeComponent();
        UpdateTreeButton();
        Localization.Loc.Instance.LanguageChanged += (_, _) => UpdateTreeButton();
        WireToggle.Click += (_, _) =>
        {
            AppSettings.Current.WireColours = WireToggle.IsChecked == true;
            AppSettings.Save();
        };
        FindBox.Submitted += step =>
        {
            if (viewModel?.SelectedTab?.Sheets is { } sheets)
                sheets.NextMatch(step);
            else
                DiagramBox.NextMatch(step);
        };
        DiagramBox.ZoomChanged += ShowZoom;
        PictureBox.ZoomChanged += ShowZoom;
        SheetBox.ZoomChanged += ShowZoom;
        EnlargedBox.ZoomChanged += () => EnlargedZoomText.Text = Percent(EnlargedBox.Magnification);
        // Like the drawings, a page begins at its normal size
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.DocumentProperty, typeof(FlowDocumentScrollViewer)).AddValueChanged(PageBox, (_, _) =>
        {
            PageBox.Zoom = 100;
            ShowZoom();
        });
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.ZoomProperty, typeof(FlowDocumentScrollViewer)).AddValueChanged(PageBox, (_, _) => ShowZoom());
        DataContextChanged += (_, _) => Attach(DataContext as WorkspaceViewModel);
        SizeChanged += (_, _) => FitTree();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                return;
            // The settings page may have changed these
            WireToggle.IsChecked = AppSettings.Current.WireColours;
            // The button is only for now: the setting counts at the start and when it is changed
            if (paintSetting != AppSettings.Current.PaintWires)
                PaintToggle.IsChecked = paintSetting = AppSettings.Current.PaintWires;
            DiagramBox.AlwaysLight = AppSettings.Current.LightDiagrams;
            // So that the shortcuts work right away
            Dispatcher.BeginInvoke(() =>
            {
                if (treeWidth == null)
                    Search.FocusBox();
                else
                    TreeButton.Focus();
            }, System.Windows.Threading.DispatcherPriority.Input);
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
            viewModel.PropertyChanged -= OnViewModelChanged;
        }
        viewModel = value;
        if (viewModel != null)
        {
            viewModel.NodeRevealed += OnNodeRevealed;
            viewModel.DocumentOpening += OnDocumentOpening;
            viewModel.PropertyChanged += OnViewModelChanged;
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

    void OnToggleTree(object sender, RoutedEventArgs e) => ToggleTree();

    void ToggleTree()
    {
        treeMadeRoom = false;
        ShowTree(treeWidth != null);
    }

    void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkspaceViewModel.ShowComponent) or nameof(WorkspaceViewModel.ShowWire) or nameof(WorkspaceViewModel.ShowLegend))
            FitTree();
    }

    /// <summary>In a narrow window the tree becomes narrower, or makes room completely, while the panel on the right is open.</summary>
    void FitTree()
    {
        // The panel with its margin, and the splitter with what the buttons above a diagram need
        const double panel = 328, diagram = 12 + 400, least = 240, most = 640;
        bool isPanelOpen = viewModel is { ShowLegend: true } or { ShowComponent: true } or { ShowWire: true };
        double room = ActualWidth - diagram - (isPanelOpen ? panel : 0);
        TreeColumn.MaxWidth = Math.Clamp(room, least, most);
        if (room < least && treeWidth == null && ActualWidth > 0)
        {
            treeMadeRoom = true;
            ShowTree(false);
        }
        else if (room >= least && treeMadeRoom)
        {
            treeMadeRoom = false;
            ShowTree(true);
        }
    }

    /// <summary>Without the tree, the diagram has its room too.</summary>
    void ShowTree(bool show)
    {
        if (show == (treeWidth == null))
            return;
        if (show)
        {
            TreeColumn.Width = treeWidth!.Value;
            TreeColumn.MinWidth = 240;
            treeWidth = null;
        }
        else
        {
            treeWidth = TreeColumn.Width;
            TreeColumn.MinWidth = 0;
            TreeColumn.Width = new GridLength(0);
            // The shortcuts need the focus to stay in here
            if (TreePane.IsKeyboardFocusWithin)
                TreeButton.Focus();
        }
        TreePane.Visibility = TreeSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        UpdateTreeButton();
    }

    void UpdateTreeButton()
    {
        bool shown = treeWidth == null;
        TreeButton.ToolTip = Localization.Loc.T(shown ? "Tree.Hide" : "Tree.Show");
        TreeButtonGlyph.Text = shown ? "\uE89F" : "\uE8A0";
        TreeButton.Margin = new Thickness(shown ? 0 : 8, 2, 6, 0);
    }

    void FocusSearch()
    {
        treeMadeRoom = false;
        ShowTree(true);
        // The box has no place yet when the tree was hidden
        UpdateLayout();
        Search.FocusBox();
    }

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

    void OnWireClicked(object? sender, WireClickedEventArgs e) => viewModel?.SelectWire(e.Wire);

    /// <summary>A place the wire comes to: its details, and the place itself in the diagram.</summary>
    void OnWireStopClick(object sender, RoutedEventArgs e) => OpenWireStop(sender, Keyboard.Modifiers == ModifierKeys.Control);

    void OnWireStopMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
            OpenWireStop(sender, newTab: true);
    }

    void OpenWireStop(object sender, bool newTab)
    {
        if (sender is not Button { DataContext: WireStopLine stop, CommandParameter: string code })
            return;
        DiagramBox.ShowPlace(stop.Place);
        if (code.Length > 0)
            viewModel?.OpenCode(code, newTab);
    }

    void OnWireLinkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && (sender as Button)?.CommandParameter is Core.Wds.WdsNode node)
            viewModel?.FollowWire(node, newTab: true);
    }

    ZoomView ActiveView => viewModel?.SelectedTab switch { { IsPicture: true } => PictureBox, { IsSheets: true } => SheetBox, _ => DiagramBox };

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
    void OnFilmShadeMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Only beside the film
        if (e.OriginalSource == sender)
            viewModel?.CloseFilmCommand.Execute(null);
    }

    void OnFilmVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (FilmBox.IsVisible)
            Dispatcher.BeginInvoke(FilmBox.Focus, System.Windows.Threading.DispatcherPriority.Input);
    }

    void OnEnlargedVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (EnlargedBox.IsVisible)
            Dispatcher.BeginInvoke(EnlargedBox.Focus, System.Windows.Threading.DispatcherPriority.Input);
    }

    void OnPrint(object sender, RoutedEventArgs e) => OfferPrint();

    /// <summary>A text simply gets printed; of a drawing one can have the whole, what is in the window, or a large one on several pages.</summary>
    void OfferPrint()
    {
        if (viewModel?.SelectedTab is not { } tab)
            return;
        if (tab.Diagram == null && tab.Picture == null && tab.Sheets == null)
        {
            Print(PrintExtent.Whole);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = PrintButton, Placement = PlacementMode.Bottom };
        Add("Print.Whole", PrintExtent.Whole);
        Add("Print.Visible", PrintExtent.Visible, ActiveView.Magnification > 1.001);
        menu.Items.Add(new Separator());
        Add("Print.Pages4", PrintExtent.Pages4);
        Add("Print.Pages9", PrintExtent.Pages9);
        if (tab.Sheets is { HasSeveral: true } sheets)
        {
            menu.Items.Add(new Separator());
            var all = new MenuItem { Header = Localization.Loc.T("Print.AllSheets", sheets.Count) };
            all.Click += (_, _) => Dispatcher.BeginInvoke(() => Print(PrintExtent.Whole, allSheets: true));
            menu.Items.Add(all);
        }
        menu.IsOpen = true;

        void Add(string key, PrintExtent extent, bool enabled = true)
        {
            var item = new MenuItem { Header = Localization.Loc.T(key), IsEnabled = enabled };
            // After the menu has closed: the dialog of the printer belongs to the window
            item.Click += (_, _) => Dispatcher.BeginInvoke(() => Print(extent));
            menu.Items.Add(item);
        }
    }

    void Print(PrintExtent extent, bool allSheets = false)
    {
        if (viewModel?.SelectedTab is not { } tab)
            return;
        string title = $"{viewModel.CarTitle} {viewModel.CarChassis} – {tab.Title}" + (tab.Detail.Length > 0 ? $" ({tab.Detail})" : "");
        try
        {
            if (tab.Diagram is { } diagram)
                Printer.Print(diagram, extent, DiagramBox.VisiblePart, title, WireToggle.IsChecked == true, PaintToggle.IsChecked == true);
            else if (tab.Picture is { } picture)
                Printer.Print(picture, extent, PictureBox.VisiblePart, title);
            else if (tab.Sheets is { } sheets && allSheets)
                Printer.Print(sheets, title);
            else if (tab.Sheets is { Picture: { } scan, PicturePage: { } shown } several)
                Printer.Print(scan, new Rect(0, 0, Core.Manuals.ManualPage.Width, shown.Height), extent, SheetBox.VisiblePart, several.HasSeveral ? $"{title}, {several.PageText}" : title);
            else if (tab.Page is { } page)
                Printer.Print(page, title);
        }
        catch (Exception ex) when (ex is System.Printing.PrintSystemException or InvalidOperationException or InvalidDataException)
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
        if (viewModel.HasFilm)
        {
            if (key != Key.Escape)
                return;
            viewModel.CloseFilmCommand.Execute(null);
            e.Handled = true;
            return;
        }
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
                FocusSearch();
                break;
            case (ModifierKeys.Control, Key.F):
                if (viewModel.SelectedTab?.IsPage == true)
                    PageBox.Find();
                else if (viewModel.SelectedTab?.CanFind == true)
                    FindBox.FocusBox();
                else
                    FocusSearch();
                break;
            case (ModifierKeys.Control, Key.B):
                ToggleTree();
                break;
            case (ModifierKeys.Control, Key.W or Key.F4):
                viewModel.CloseTabCommand.Execute(null);
                break;
            case (ModifierKeys.Control, Key.P):
                OfferPrint();
                break;
            case (ModifierKeys.Alt, Key.Left):
                viewModel.SelectedTab?.Go(-1);
                break;
            case (ModifierKeys.Alt, Key.Right):
                viewModel.SelectedTab?.Go(1);
                break;
            // In a long list of the tree they mean the list
            case (ModifierKeys.None, Key.PageDown) when viewModel.SelectedTab?.Sheets != null && !TreePane.IsKeyboardFocusWithin:
                viewModel.SelectedTab.Sheets.Go(1);
                break;
            case (ModifierKeys.None, Key.PageUp) when viewModel.SelectedTab?.Sheets != null && !TreePane.IsKeyboardFocusWithin:
                viewModel.SelectedTab.Sheets.Go(-1);
                break;
            case (ModifierKeys.None, Key.Escape) when viewModel.ShowLegend && Keyboard.FocusedElement is not TextBox:
                viewModel.ShowLegend = false;
                break;
            case (ModifierKeys.None, Key.Escape) when viewModel.HasComponent && Keyboard.FocusedElement is not TextBox:
                viewModel.CloseComponentCommand.Execute(null);
                break;
            case (ModifierKeys.None, Key.Escape) when viewModel.HasWire && Keyboard.FocusedElement is not TextBox:
                viewModel.CloseWireCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
