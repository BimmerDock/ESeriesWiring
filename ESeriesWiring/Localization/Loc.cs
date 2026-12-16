using System.ComponentModel;
using System.Globalization;

namespace ESeriesWiring.Localization;

public enum AppLanguage
{
    English,
    Hungarian,
}

/// <summary>
/// Runtime-switchable UI strings.
/// XAML: <c>Text="{l:T Nav.Home}"</c> (or <c>{Binding [Nav.Home], Source={x:Static l:Loc.Instance}}</c>).
/// Code: <c>Loc.T("Nav.Home")</c>, <c>Loc.T("Home.Chassis", count)</c>.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? LanguageChanged;

    public AppLanguage Language { get; private set; } = AppLanguage.English;

    public CultureInfo Culture => Language == AppLanguage.Hungarian ? CultureInfo.GetCultureInfo("hu-HU") : CultureInfo.GetCultureInfo("en-US");

    public string this[string key] => Get(key);

    public static string T(string key) => Instance.Get(key);

    public static string T(string key, params object?[] args) => string.Format(Instance.Culture, Instance.Get(key), args);

    /// <summary>The text of a key that may not exist (e.g. a description of a standard table); null when it does not.</summary>
    public static string? TryT(string key) => Strings.Table.ContainsKey(key) ? Instance.Get(key) : null;

    public void SetLanguage(AppLanguage language)
    {
        if (language == Language)
            return;
        Language = language;
        // "Item[]" refreshes every indexer binding in the UI
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    string Get(string key)
    {
        if (!Strings.Table.TryGetValue(key, out var entry))
            return key;
        return Language == AppLanguage.Hungarian ? entry.Hu : entry.En;
    }
}
