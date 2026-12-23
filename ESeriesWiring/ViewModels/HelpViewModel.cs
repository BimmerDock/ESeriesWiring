using ESeriesWiring.Localization;

namespace ESeriesWiring.ViewModels;

/// <param name="Glyph">The icon of the button it is about, where there is one.</param>
public sealed record HelpItem(string Glyph, string Title, string Text);

public sealed record HelpSection(string Title, IReadOnlyList<HelpItem> Items);

public sealed record HelpKey(string Keys, string Text);

/// <summary>The built-in help: how to find, read and print something, the keys, and the legend of the diagrams.</summary>
public sealed class HelpViewModel(LegendViewModel legend) : PageViewModel("Nav.Help")
{
    /// <summary>Every item has its title under its key, and its text under the key with ".Text" added.</summary>
    internal static readonly (string Title, (string Glyph, string Key)[] Items)[] Contents =
    [
        ("Help.Start",
        [
            ("", "Help.ReadIn"), ("", "Help.Car"), ("", "Help.Vin"), ("", "Help.Filter"), ("\uE73A", "Help.Options"), ("", "Help.Open"),
        ]),
        ("Help.Finding",
        [
            ("", "Help.Search"), ("", "Help.SearchAll"), ("", "Help.Tree"), ("", "Help.HideTree"),
        ]),
        ("Help.Diagram",
        [
            ("", "Help.Zoom"), ("", "Help.Codes"), ("", "Help.Follow"), ("\uE9D5", "Help.Pins"), ("", "Help.Wires"), ("", "Help.Legend"), ("", "Help.Find"), ("", "Help.Print"), ("\uE74E", "Help.Save"),
        ]),
        ("Help.More",
        [
            ("\uE734", "Help.Marks"), ("\uE89A", "Help.Side"), ("", "Help.Editions"), ("\uE736", "Help.Manuals"), ("", "Help.Tabs"), ("", "Help.Library"),
        ]),
    ];

    static readonly (string Keys, string Text)[] KeyList =
    [
        ("Ctrl+K", "Help.Key.Search"), ("Ctrl+F", "Help.Key.Find"), ("Ctrl+B", "Help.Key.Tree"), ("Ctrl+P", "Help.Key.Print"), ("Ctrl+S", "Help.Key.Save"), ("Ctrl+D", "Help.Key.Star"), ("Ctrl+W", "Help.Key.Close"),
        ("Help.Keys.CtrlClick", "Help.Key.NewTab"), ("Help.Keys.ShiftClick", "Help.Key.Side"), ("Help.Keys.Back", "Help.Key.Back"), ("+  −  0", "Help.Key.Zoom"), ("Help.Keys.DoubleClick", "Help.Key.DoubleClick"),
        ("Esc", "Help.Key.Escape"), ("Page Up / Page Down", "Help.Key.Sheet"), ("F1", "Help.Key.Help"),
    ];

    public LegendViewModel Legend { get; } = legend;

    public IReadOnlyList<HelpSection> Sections => Contents
        .Select(s => new HelpSection(Loc.T(s.Title), s.Items.Select(i => new HelpItem(i.Glyph, Loc.T(i.Key), Loc.T(i.Key + ".Text"))).ToList())).ToList();

    public IReadOnlyList<HelpKey> Keys => KeyList.Select(k => new HelpKey(Loc.TryT(k.Keys) ?? k.Keys, Loc.T(k.Text))).ToList();

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(Keys));
    }
}
