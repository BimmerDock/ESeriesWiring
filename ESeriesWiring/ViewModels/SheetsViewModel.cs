using System.Windows.Input;
using System.Windows.Media;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Manuals;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>A document of the PDF manuals: scanned pages that one goes through, and that can be searched.</summary>
public sealed class SheetsViewModel : ObservableObject
{
    readonly WiringLibrary library;
    IReadOnlyList<(int Page, IReadOnlyList<ManualLine> Lines)> matches = [];
    int index, match;
    string words = "";

    public SheetsViewModel(WiringLibrary library, ManualSheets sheets)
    {
        this.library = library;
        Sheets = sheets;
        NextCommand = new RelayCommand(() => Go(1), () => index < Count - 1);
        PreviousCommand = new RelayCommand(() => Go(-1), () => index > 0);
    }

    public ManualSheets Sheets { get; }

    public int Count => Sheets.Pages.Count;

    public bool HasSeveral => Count > 1;

    public ManualSheet Page => Sheets.Pages[index];

    /// <summary>The scan of the page; until it is drawn, that of the page before.</summary>
    public ImageSource? Picture { get; private set; }

    /// <summary>The page whose scan is shown.</summary>
    public ManualSheet? PicturePage { get; private set; }

    public string? Problem { get; private set; }

    public string PageText => Loc.T("Sheets.Page", index + 1, Count);

    public string PageTitle => Page.Title;

    public ICommand NextCommand { get; }

    public ICommand PreviousCommand { get; }

    /// <summary>The page changed, or what is marked in it.</summary>
    public event Action? MarksChanged;

    public int Index
    {
        get => index;
        private set
        {
            if (index == value)
                return;
            index = value;
            foreach (string name in new[] { nameof(Page), nameof(PageText), nameof(PageTitle) })
                OnPropertyChanged(name);
            CommandManager.InvalidateRequerySuggested();
            _ = DrawAsync();
        }
    }

    public void Go(int step) => Index = Math.Clamp(index + step, 0, Count - 1);

    public async Task DrawAsync()
    {
        var wanted = Page;
        ImageSource? picture = null;
        string? problem = null;
        try
        {
            picture = await Task.Run(() => ManualRenderer.RenderAsync(library, Sheets.Manual, wanted.Page));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Error($"{Sheets.Manual}, page {wanted.Page + 1} cannot be drawn", ex);
            problem = Loc.T("Doc.Damaged", Sheets.Manual, ex.Message);
        }
        // Someone who goes through the pages quickly is further already
        if (wanted != Page)
            return;
        (Picture, PicturePage, Problem) = (picture, wanted, problem);
        foreach (string name in new[] { nameof(PicturePage), nameof(Picture), nameof(Problem) })
            OnPropertyChanged(name);
        MarksChanged?.Invoke();
    }

    /// <summary>The PDF file these pages are from.</summary>
    /// <exception cref="InvalidDataException">The library does not have it.</exception>
    public byte[] ReadManual() => library.ReadManual(Sheets.Manual) ?? throw new InvalidDataException(Sheets.Manual);

    /// <summary>A page for the printer.</summary>
    public Task<ImageSource> RenderAsync(int page) => ManualRenderer.RenderAsync(library, Sheets.Manual, Sheets.Pages[page].Page);

    // ---- Finding text --------------------------------------------------------------------------------------------

    /// <summary>"3 / 12", over all pages.</summary>
    public string MatchText => words.Length == 0 ? "" : matches.Count == 0 ? "0" : $"{match + 1} / {matches.Count}";

    public IEnumerable<ManualLine> Marks => matches.Where(m => m.Page == index).SelectMany(m => m.Lines);

    public IReadOnlyList<ManualLine>? CurrentMark => matches.Count > 0 && matches[match].Page == index ? matches[match].Lines : null;

    /// <summary>Marks a text in all pages and goes to the first place that has it.</summary>
    public void Find(string text)
    {
        text = text.Trim();
        if (text == words)
            return;
        words = text;
        matches = Sheets.Find(text);
        match = 0;
        ShowMatch();
    }

    public void NextMatch(int step)
    {
        if (matches.Count == 0)
            return;
        match = (match + step + matches.Count) % matches.Count;
        ShowMatch();
    }

    void ShowMatch()
    {
        OnPropertyChanged(nameof(MatchText));
        if (matches.Count > 0)
            Index = matches[match].Page;
        MarksChanged?.Invoke();
    }

    public void Refresh() => OnPropertyChanged(nameof(PageText));
}
