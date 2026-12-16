using ESeriesWiring.Localization;
using ESeriesWiring.Mvvm;

namespace ESeriesWiring.ViewModels;

/// <summary>Base of every page of the main window.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(string titleKey)
    {
        TitleKey = titleKey;
        Loc.Instance.LanguageChanged += (_, _) => OnLanguageChanged();
    }

    public string TitleKey { get; }

    public string Title => Loc.T(TitleKey);

    /// <summary>Called every time the page is shown.</summary>
    public virtual void OnNavigatedTo()
    {
    }

    /// <summary>Texts built in code are refreshed here; XAML bindings to Loc refresh themselves.</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(nameof(Title));
}

/// <summary>An entry of the navigation pane.</summary>
public sealed class NavItem : ObservableObject
{
    public NavItem(string titleKey, string glyph, PageViewModel page)
    {
        TitleKey = titleKey;
        Glyph = glyph;
        Page = page;
        Loc.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(Title));
    }

    public string TitleKey { get; }

    public string Title => Loc.T(TitleKey);

    public string Glyph { get; }

    public PageViewModel Page { get; }

    // Screen readers and UI automation read the item by this name
    public override string ToString() => Title;
}
