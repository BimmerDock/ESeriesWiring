using System.Windows.Input;
using System.Windows.Media;
using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.ViewModels;

public sealed record LegendEntry(ImageSource Picture, string Text)
{
    /// <summary>A large picture has its text below instead of beside it.</summary>
    public bool IsLarge => Picture.Width > 150;
}

public sealed record LegendColour(string Code, string Name, Brush Brush);

/// <summary>An icon of the lists.</summary>
public sealed record LegendIcon(string Glyph, string Name);

/// <summary>What the symbols, wire colours and icons mean. The pictures of the symbols are from the WDS of the user.</summary>
public sealed class LegendViewModel : ObservableObject
{
    Core.Documents.Legend? legend;
    bool isLoaded, isSearching, isMissing;

    public LegendViewModel()
    {
        SearchCommand = new AsyncRelayCommand(AddFromWdsAsync, () => !IsSearching);
        Loc.Instance.LanguageChanged += (_, _) => Refresh();
        LibraryService.Changed += () =>
        {
            legend = null;
            isLoaded = false;
            IsMissing = false;
            Refresh();
        };
    }

    public ICommand SearchCommand { get; }

    public IReadOnlyList<LegendEntry> Symbols { get; private set; } = [];

    public IReadOnlyList<LegendColour> Colours { get; private set; } = MakeColours();

    public IReadOnlyList<LegendIcon> Icons { get; private set; } = MakeIcons();

    public bool IsSearching
    {
        get => isSearching;
        private set => SetProperty(ref isSearching, value);
    }

    /// <summary>Why the symbols are missing.</summary>
    public string MissingText => Loc.T(HasWds ? "Legend.Missing" : "Legend.NoWds");

    /// <summary>Without a WDS in the library there is nothing to search for.</summary>
    public bool HasWds => LibraryService.Library?.Editions.Any(e => !e.IsIsta && !e.IsManuals) == true;

    /// <summary>The library is from before the symbols were read in, and no WDS was found to add them from; or it has no WDS at all.</summary>
    public bool IsMissing
    {
        get => isMissing;
        private set => SetProperty(ref isMissing, value);
    }

    /// <summary>Called when the legend becomes visible.</summary>
    public void Load()
    {
        if (isLoaded || LibraryService.Library is not { } library)
            return;
        isLoaded = true;
        try
        {
            legend = library.ReadLegend();
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            Log.Error("The legend cannot be read", ex);
        }
        Refresh();
        if (legend == null && HasWds)
            _ = AddFromWdsAsync();
        else
            IsMissing = legend == null;
    }

    /// <summary>A library of the first version lacks the symbols: they take a moment to add when the WDS is still there.</summary>
    async Task AddFromWdsAsync()
    {
        if (LibraryService.Library is not { } library || IsSearching)
            return;
        IsSearching = true;
        IsMissing = false;
        try
        {
            bool added = await Task.Run(() => WdsSource.Best(LibraryViewModel.FixedDrives().SelectMany(d => WdsSource.Find(d, 3)))
                .Where(s => library.Editions.Any(e => e.Id == s.Edition))
                .Any(s => LibraryBuilder.AddLegend(library.FilePath, s)));
            Log.Info($"Legend added to the library: {added}");
            if (library == LibraryService.Library)
                legend = library.ReadLegend();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            Log.Error("The legend cannot be added to the library", ex);
        }
        finally
        {
            IsSearching = false;
        }
        IsMissing = legend == null;
        Refresh();
    }

    void Refresh()
    {
        Symbols = (legend?.Symbols ?? [])
            .Select(s => (Picture: Labels.Picture(s.Picture), Text: Loc.TryT("Legend." + s.Name) ?? string.Join("\n", s.Text)))
            .Where(s => s.Picture != null).Select(s => new LegendEntry(s.Picture!, s.Text)).ToList();
        Colours = MakeColours();
        Icons = MakeIcons();
        foreach (string name in new[] { nameof(Symbols), nameof(Colours), nameof(Icons), nameof(MissingText), nameof(HasWds) })
            OnPropertyChanged(name);
    }

    static List<LegendColour> MakeColours() => WireColours.All.Select(c =>
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Hex));
        brush.Freeze();
        return new LegendColour(c.Code, Loc.T("Wire." + c.Code), brush);
    }).ToList();

    static List<LegendIcon> MakeIcons() =>
    [
        new(Labels.ComponentGlyph, Loc.T("Kind.Component")),
        .. DocKinds.Order.Where(k => k != DocKind.Other).Select(k => new LegendIcon(Labels.Glyph(k), Labels.Kind(k))),
    ];
}
