using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ESeriesWiring.Controls;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Localization;
using ESeriesWiring.Services;
using ESeriesWiring.ViewModels;

namespace ESeriesWiring.Views;

/// <summary>An open document with its title, tools and note.</summary>
public partial class DocumentView : UserControl
{
    /// <summary>The setting the button for painted wires began with.</summary>
    bool? paintSetting;
    string? suggestion, saved;

    public DocumentView()
    {
        InitializeComponent();
        CloseButton.Visibility = Visibility.Collapsed;
        WireToggle.Click += (_, _) =>
        {
            AppSettings.Current.WireColours = WireToggle.IsChecked == true;
            AppSettings.Save();
        };
        FindBox.Submitted += step =>
        {
            if (Tab?.Sheets is { } sheets)
                sheets.NextMatch(step);
            else
                DiagramBox.NextMatch(step);
        };
        DiagramBox.ZoomChanged += ShowZoom;
        PictureBox.ZoomChanged += ShowZoom;
        SheetBox.ZoomChanged += ShowZoom;
        // Like the drawings, a page begins at its normal size
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.DocumentProperty, typeof(FlowDocumentScrollViewer)).AddValueChanged(PageBox, (_, _) =>
        {
            PageBox.Zoom = 100;
            ShowZoom();
        });
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.ZoomProperty, typeof(FlowDocumentScrollViewer)).AddValueChanged(PageBox, (_, _) => ShowZoom());
        DataContextChanged += (_, _) => HideSaved();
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
        };
    }

    TabViewModel? Tab => DataContext as TabViewModel;

    /// <summary>The second pane: it can be closed, the first one opens it.</summary>
    public bool IsSide
    {
        get;
        set
        {
            field = value;
            CloseButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            SideToggle.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>There is a second pane.</summary>
    public bool IsSplit
    {
        set => SideToggle.IsChecked = value;
    }

    void OnToggleSide(object sender, RoutedEventArgs e)
    {
        Tab?.Workspace.ToggleSideCommand.Execute(null);
        SideToggle.IsChecked = Tab?.Workspace.HasSide == true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        Use();
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        Use();
        base.OnPreviewGotKeyboardFocus(e);
    }

    void Use()
    {
        if (Tab?.Workspace is { HasSide: true } workspace)
            workspace.IsSideActive = IsSide;
    }

    /// <summary>What a drawing was found by is marked in it; that ends with the next one, unlike what was typed above the drawing.</summary>
    public void OnOpening(string? words)
    {
        HideSaved();
        if (words != null)
            FindBox.Text = suggestion = words;
        else if (suggestion != null && FindBox.Text == suggestion)
            FindBox.Text = "";
        if (words == null)
            suggestion = null;
    }

    void OnCodeClicked(object? sender, CodeClickedEventArgs e) => Tab?.Workspace.OpenCode(e.Code, e.NewTab);

    void OnWireClicked(object? sender, WireClickedEventArgs e) => Tab?.Workspace.SelectWire(e.Wire);

    public void ShowPlace(DiagramPoint place) => DiagramBox.ShowPlace(place);

    /// <summary>A note that was just opened is to be written.</summary>
    void OnNoteVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => FocusNewNote(NoteBox);

    internal static void FocusNewNote(TextBox box)
    {
        if (box is { IsVisible: true, Text.Length: 0 })
            box.Dispatcher.BeginInvoke(box.Focus, System.Windows.Threading.DispatcherPriority.Input);
    }

    // ---- Zoom and find -------------------------------------------------------------------------------------------

    ZoomView ActiveView => Tab switch { { IsPicture: true } => PictureBox, { IsSheets: true } => SheetBox, _ => DiagramBox };

    bool IsPage => Tab?.IsPage == true;

    internal static string Percent(double magnification) => $"{magnification * 100:0} %";

    void ShowZoom() => ZoomText.Text = IsPage ? Percent(PageBox.Zoom / 100) : Percent(ActiveView.Magnification);

    void OnZoomIn(object sender, RoutedEventArgs e)
    {
        if (IsPage)
            PageBox.IncreaseZoom();
        else
            ActiveView.ZoomIn();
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

    /// <summary>Ctrl+F; false when there is nothing to find anything in.</summary>
    public bool Find()
    {
        if (IsPage)
            PageBox.Find();
        else if (Tab?.CanFind == true)
            FindBox.FocusBox();
        else
            return false;
        return true;
    }

    /// <summary>Where the title would have no room next to them, the tools go below it.</summary>
    void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 780;
        Grid.SetRow(ToolBox, narrow ? 1 : 0);
        Grid.SetColumn(ToolBox, narrow ? 0 : 3);
        Grid.SetColumnSpan(ToolBox, narrow ? 4 : 1);
        ToolBox.Margin = new Thickness(0, narrow ? 6 : 0, 0, 0);
        FindBox.Width = narrow ? 120 : 170;
    }

    // ---- Paper and files -----------------------------------------------------------------------------------------

    void OnPrint(object sender, RoutedEventArgs e) => OfferPrint();

    /// <summary>A text simply gets printed; of a drawing one can have the whole, what is in the window, or a large one on several pages.</summary>
    public void OfferPrint()
    {
        if (Tab is not { CanSave: true } tab)
            return;
        if (tab.IsPage)
        {
            Print(PrintExtent.Whole);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = PrintButton, Placement = PlacementMode.Bottom };
        Add(menu, "Print.Whole", () => Print(PrintExtent.Whole));
        Add(menu, "Print.Visible", () => Print(PrintExtent.Visible), IsZoomed);
        menu.Items.Add(new Separator());
        Add(menu, "Print.Pages4", () => Print(PrintExtent.Pages4));
        Add(menu, "Print.Pages9", () => Print(PrintExtent.Pages9));
        if (tab.Sheets is { HasSeveral: true } sheets)
        {
            menu.Items.Add(new Separator());
            Add(menu, "Print.AllSheets", () => Print(PrintExtent.Whole, allSheets: true), arguments: sheets.Count);
        }
        menu.IsOpen = true;
    }

    bool IsZoomed => ActiveView.Magnification > 1.001;

    void Add(ContextMenu menu, string key, Action act, bool enabled = true, params object[] arguments)
    {
        var item = new MenuItem { Header = Loc.T(key, arguments), IsEnabled = enabled };
        // After the menu has closed: the dialog belongs to the window
        item.Click += (_, _) => Dispatcher.BeginInvoke(act);
        menu.Items.Add(item);
    }

    void OnSave(object sender, RoutedEventArgs e) => OfferSave();

    /// <summary>A picture for a message or forum, or a PDF that stays sharp.</summary>
    public void OfferSave()
    {
        if (Tab is not { CanSave: true } tab)
            return;
        var menu = new ContextMenu { PlacementTarget = SaveButton, Placement = PlacementMode.Bottom };
        bool isPage = tab.IsPage || tab.IsSheets;
        Add(menu, isPage ? "Save.Pdf.Page" : "Save.Pdf.Whole", () => Save(pdf: true));
        if (!tab.IsPage)
            Add(menu, "Save.Pdf.Visible", () => Save(pdf: true, visible: true), IsZoomed);
        if (tab.Sheets is { HasSeveral: true } sheets)
            Add(menu, "Save.Pdf.AllSheets", () => Save(pdf: true, allSheets: true), arguments: sheets.Count);
        menu.Items.Add(new Separator());
        Add(menu, isPage ? "Save.Png.Page" : "Save.Png.Whole", () => Save(pdf: false));
        if (!tab.IsPage)
            Add(menu, "Save.Png.Visible", () => Save(pdf: false, visible: true), IsZoomed);
        menu.IsOpen = true;
    }

    void Save(bool pdf, bool visible = false, bool allSheets = false)
    {
        if (Tab is not { } tab || ToExport(visible, allSheets) is not { } content)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Exporter.FileName($"{tab.Workspace.CarChassis.Replace(" · ", "-")} {tab.Title}"),
            DefaultExt = pdf ? ".pdf" : ".png",
            Filter = Loc.T(pdf ? "Save.Filter.Pdf" : "Save.Filter.Png") + (pdf ? "|*.pdf" : "|*.png"),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Save(content, pdf, dialog.FileName);
    }

    internal void Save(ExportContent content, bool pdf, string path)
    {
        HideSaved();
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            if (pdf)
                Exporter.SavePdf(content, path);
            else
                Exporter.SavePng(content, path);
            saved = path;
            SavedText.Text = Loc.T("Save.Done", Path.GetFileName(path));
            SavedText.ToolTip = path;
            SavedBar.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException or OverflowException or Microsoft.Data.Sqlite.SqliteException or System.Runtime.InteropServices.ExternalException)
        {
            Log.Error($"{path} cannot be saved", ex);
            MessageBox.Show(Loc.T("Error.Save", ex.Message), Loc.T("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    void HideSaved() => SavedBar.Visibility = Visibility.Collapsed;

    void OnHideSaved(object sender, RoutedEventArgs e) => HideSaved();

    void OnOpenSaved(object sender, RoutedEventArgs e) => Start(saved!, "");

    void OnShowSaved(object sender, RoutedEventArgs e) => Start("explorer.exe", $"/select,\"{saved}\"");

    static void Start(string file, string arguments)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            Log.Error($"{file} cannot be opened", ex);
            MessageBox.Show(Loc.T("Error.OpenFile", ex.Message), Loc.T("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>What is open, for paper or a file.</summary>
    internal ExportContent? ToExport(bool visible, bool allSheets)
    {
        if (Tab is not { } tab)
            return null;
        string title = $"{tab.Workspace.CarTitle} {tab.Workspace.CarChassis} – {tab.Title}" + (tab.Detail.Length > 0 ? $" ({tab.Detail})" : "");
        if (tab.Diagram is { } diagram)
            return ExportContent.Of(diagram, visible ? DiagramBox.VisiblePart : null, title, WireToggle.IsChecked == true, PaintToggle.IsChecked == true);
        if (tab.Picture is { } picture)
            return ExportContent.Of(picture, new Rect(0, 0, picture.Width, picture.Height), visible ? PictureBox.VisiblePart : null, title);
        if (tab.Sheets is { } sheets && (allSheets || !visible))
            return ExportContent.Of(sheets, allSheets, title);
        if (tab.Sheets is { Picture: { } scan, PicturePage: { } shown } several)
            return ExportContent.Of(scan, new Rect(0, 0, Core.Manuals.ManualPage.Width, shown.Height), SheetBox.VisiblePart, several.HasSeveral ? $"{title}, {several.PageText}" : title);
        return tab.BuildForPaper() is { } page ? ExportContent.Of(page, title) : null;
    }

    void Print(PrintExtent extent, bool allSheets = false)
    {
        if (ToExport(extent == PrintExtent.Visible, allSheets) is not { } content)
            return;
        try
        {
            Printer.Print(content, extent);
        }
        catch (Exception ex) when (ex is System.Printing.PrintSystemException or InvalidOperationException or InvalidDataException)
        {
            Log.Error("Printing failed", ex);
            MessageBox.Show(Loc.T("Error.Print", ex.Message), Loc.T("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
