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

    public WorkspaceView()
    {
        InitializeComponent();
        UpdateTreeButton();
        Localization.Loc.Instance.LanguageChanged += (_, _) => UpdateTreeButton();
        EnlargedBox.ZoomChanged += () => EnlargedZoomText.Text = DocumentView.Percent(EnlargedBox.Magnification);
        DataContextChanged += (_, _) => Attach(DataContext as WorkspaceViewModel);
        SizeChanged += (_, _) => FitTree();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                return;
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

    void OnDocumentOpening(bool inSide, string? words) => (inSide ? SideBox : MainBox).OnOpening(words);

    /// <summary>The pane that was used last.</summary>
    DocumentView ActiveBox => viewModel?.IsSideActive == true ? SideBox : MainBox;

    /// <summary>The second pane gets half of the room, and gives it back.</summary>
    void ShowSide(bool show)
    {
        SideColumn.MinWidth = show ? 240 : 0;
        SideColumn.Width = show ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        MainColumn.Width = new GridLength(1, GridUnitType.Star);
        MainBox.IsSplit = show;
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
        else if (e.PropertyName == nameof(WorkspaceViewModel.HasSide))
        {
            ShowSide(viewModel!.HasSide);
            FitTree();
        }
    }

    /// <summary>In a narrow window the tree becomes narrower, or makes room completely, while the panel on the right is open.</summary>
    void FitTree()
    {
        // The panel with its margin, and the splitter with what the buttons above a diagram need
        const double panel = 328, diagram = 12 + 400, least = 240, most = 640;
        bool isPanelOpen = viewModel is { ShowLegend: true } or { ShowComponent: true } or { ShowWire: true };
        double room = ActualWidth - diagram * (viewModel?.HasSide == true ? 2 : 1) - (isPanelOpen ? panel : 0);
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
            Activate(node, Keyboard.Modifiers == ModifierKeys.Control, Keyboard.Modifiers == ModifierKeys.Shift);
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
        Activate(node, Keyboard.Modifiers == ModifierKeys.Control, Keyboard.Modifiers == ModifierKeys.Shift);
        e.Handled = true;
    }

    /// <summary>A click opens a document; a folder opens or closes, and a component shows its details as well.</summary>
    void Activate(TreeNodeViewModel node, bool newTab, bool beside = false)
    {
        if (node.Node.IsDocument)
        {
            if (beside)
                viewModel?.OpenBeside(node.Node);
            else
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

    // ---- Menus of the lists --------------------------------------------------------------------------------------

    void OnTreeMenu(object sender, ContextMenuEventArgs e) => FillMenu(Tree, e, NodeAt(e.OriginalSource)?.Node);

    void OnResultMenu(object sender, ContextMenuEventArgs e) => FillMenu(ResultList, e, (Above<ListBoxItem>(e.OriginalSource)?.DataContext as SearchResult)?.Node);

    void OnMarkMenu(object sender, ContextMenuEventArgs e) => FillMenu(MarkList, e, (Above<ListBoxItem>(e.OriginalSource)?.DataContext as MarkEntry)?.Node);

    /// <summary>The ways to open a document. Other entries have no menu.</summary>
    void FillMenu(FrameworkElement list, ContextMenuEventArgs e, Core.Wds.WdsNode? node)
    {
        if (node is not { IsDocument: true } || viewModel == null)
        {
            e.Handled = true;
            return;
        }
        var menu = list.ContextMenu!;
        menu.Items.Clear();
        Add("Open.Here", "", () => viewModel.OpenNode(node, newTab: false));
        Add("Open.NewTab", "Open.NewTab.Keys", () => viewModel.OpenNode(node, newTab: true));
        Add("Side.Open", "Side.Open.Keys", () => viewModel.OpenBeside(node));

        void Add(string key, string keys, Action act)
        {
            var item = new MenuItem { Header = Localization.Loc.T(key), InputGestureText = keys.Length == 0 ? "" : Localization.Loc.T(keys) };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
    }

    // ---- Stars and notes -----------------------------------------------------------------------------------------

    void OnMarkClick(object sender, MouseButtonEventArgs e)
    {
        // The buttons of the line have their own meaning
        if (Above<Button>(e.OriginalSource) == null && Above<ListBoxItem>(e.OriginalSource)?.DataContext is MarkEntry { Node: { } node })
            Open(node);
    }

    void OnMarkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && Above<ListBoxItem>(e.OriginalSource)?.DataContext is MarkEntry { Node: { } node })
            viewModel?.OpenNode(node, newTab: true);
    }

    void OnMarkKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is ListBoxItem { DataContext: MarkEntry { Node: { } node } })
            Open(node);
    }

    /// <summary>With Ctrl in a new tab, with Shift in the other pane.</summary>
    void Open(Core.Wds.WdsNode node)
    {
        if (Keyboard.Modifiers == ModifierKeys.Shift)
            viewModel?.OpenBeside(node);
        else
            viewModel?.OpenNode(node, Keyboard.Modifiers == ModifierKeys.Control);
    }

    void OnDeleteMark(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MarkEntry entry)
            return;
        // A star is set again quickly, a note is gone
        if (entry.Note.Length > 0 && MessageBox.Show(Localization.Loc.T("Mark.Delete.Ask", entry.Name), Localization.Loc.T("App.Name"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        viewModel?.DeleteMarkCommand.Execute(entry);
    }

    void OnNoteVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => DocumentView.FocusNewNote((TextBox)sender);

    // ---- Results, links, tabs ------------------------------------------------------------------------------------

    void OnResultClick(object sender, MouseButtonEventArgs e)
    {
        if (Above<ListBoxItem>(e.OriginalSource)?.DataContext is SearchResult result)
            OpenResult(result);
    }

    void OpenResult(SearchResult result)
    {
        if (Keyboard.Modifiers == ModifierKeys.Shift)
            viewModel?.OpenBeside(result.Node);
        else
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
            OpenResult(result);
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

    // ---- The wire ------------------------------------------------------------------------------------------------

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
        ActiveBox.ShowPlace(stop.Place);
        if (code.Length > 0)
            viewModel?.OpenCode(code, newTab);
    }

    void OnWireLinkMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && (sender as Button)?.CommandParameter is Core.Wds.WdsNode node)
            viewModel?.FollowWire(node, newTab: true);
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
                if (!ActiveBox.Find())
                    FocusSearch();
                break;
            case (ModifierKeys.Control, Key.B):
                ToggleTree();
                break;
            case (ModifierKeys.Control, Key.W or Key.F4):
                viewModel.CloseTabCommand.Execute(null);
                break;
            case (ModifierKeys.Control, Key.P):
                ActiveBox.OfferPrint();
                break;
            case (ModifierKeys.Control, Key.S):
                ActiveBox.OfferSave();
                break;
            case (ModifierKeys.Control, Key.D):
                viewModel.ActiveTab?.Mark?.ToggleStarCommand.Execute(null);
                break;
            case (ModifierKeys.Alt, Key.Left):
                viewModel.ActiveTab?.Go(-1);
                break;
            case (ModifierKeys.Alt, Key.Right):
                viewModel.ActiveTab?.Go(1);
                break;
            // In a long list of the tree they mean the list
            case (ModifierKeys.None, Key.PageDown) when viewModel.ActiveTab?.Sheets != null && !TreePane.IsKeyboardFocusWithin && Keyboard.FocusedElement is not TextBox:
                viewModel.ActiveTab.Sheets.Go(1);
                break;
            case (ModifierKeys.None, Key.PageUp) when viewModel.ActiveTab?.Sheets != null && !TreePane.IsKeyboardFocusWithin && Keyboard.FocusedElement is not TextBox:
                viewModel.ActiveTab.Sheets.Go(-1);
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
