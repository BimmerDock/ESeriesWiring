using System.Windows.Input;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Localization;
using ESeriesWiring.Core.Wds;
using ESeriesWiring.Mvvm;
using ESeriesWiring.Services;

namespace ESeriesWiring.ViewModels;

/// <summary>The star and the note of one document or component. The same can be shown at several places.</summary>
public sealed class MarkViewModel : ObservableObject
{
    readonly string tree, key, name;
    readonly MarkKind kind;
    bool showNote;

    public MarkViewModel(string tree, MarkKind kind, string key, string name)
    {
        (this.tree, this.kind, this.key, this.name) = (tree, kind, key, name);
        var mark = MarkService.Find(tree, kind, key);
        (Starred, Text) = (mark?.IsStarred == true, mark?.Note ?? "");
        showNote = Text.Length > 0;
        ToggleStarCommand = new RelayCommand(() => IsStarred = !IsStarred);
        ToggleNoteCommand = new RelayCommand(() => ShowNote = !ShowNote);
        // The service lives as long as the app, but this one only as long as its document is open
        System.Windows.WeakEventManager<Source, MarkEventArgs>.AddHandler(Source.Instance, nameof(Source.Changed), OnChanged);
    }

    bool Starred { get; set; }

    string Text { get; set; }

    public bool IsStarred
    {
        get => Starred;
        set
        {
            if (Starred != value)
                MarkService.Set(tree, kind, key, name, value, Text);
        }
    }

    public string Note
    {
        get => Text;
        set
        {
            string text = value.Trim().Length == 0 ? "" : value;
            if (Text != text)
                MarkService.Set(tree, kind, key, name, Starred, text);
        }
    }

    public bool HasNote => Text.Length > 0;

    public bool ShowNote
    {
        get => showNote;
        set => SetProperty(ref showNote, value);
    }

    public string StarGlyph => Starred ? "\uE735" : "\uE734";

    public string StarTip => Loc.T(Starred ? "Mark.Unstar" : "Mark.Star");

    public ICommand ToggleStarCommand { get; }

    public ICommand ToggleNoteCommand { get; }

    void OnChanged(object? sender, MarkEventArgs e)
    {
        if (e.Mark is { } changed && (changed.Tree != tree || changed.Kind != kind || !changed.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            return;
        var mark = MarkService.Find(tree, kind, key);
        (bool star, string text) = (mark?.IsStarred == true, mark?.Note ?? "");
        if (star != Starred)
        {
            Starred = star;
            foreach (string property in new[] { nameof(IsStarred), nameof(StarGlyph), nameof(StarTip) })
                OnPropertyChanged(property);
        }
        if (text == Text)
            return;
        Text = text;
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(HasNote));
    }

    /// <summary>Weak events need an object with a usual event.</summary>
    sealed class Source
    {
        public static readonly Source Instance = new();

        Source() => MarkService.Changed += mark => Changed?.Invoke(this, new MarkEventArgs(mark));

        public event EventHandler<MarkEventArgs>? Changed;
    }

    sealed class MarkEventArgs(Mark? mark) : EventArgs
    {
        public Mark? Mark { get; } = mark;
    }
}

/// <summary>A line of the list of everything the user has marked in the car.</summary>
/// <param name="Node">What it opens; null when the library does not have it any more.</param>
public sealed record MarkEntry(Mark Mark, WdsNode? Node, string Name, string Detail, string Glyph)
{
    public string Note => Mark.Note;

    public bool IsStarred => Mark.IsStarred;

    public bool IsMissing => Node == null;

    public override string ToString() => $"{Name} {Note}".Trim();
}
