using System.Windows.Threading;
using ESeriesWiring.Core.Library;
using ESeriesWiring.Localization;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Services;

/// <summary>
/// The stars and notes of the open library. They count at once in the app, and are written into the library file a moment
/// later: not with every letter of a note.
/// </summary>
public static class MarkService
{
    static readonly TimeSpan Delay = TimeSpan.FromSeconds(1.5);

    static readonly Lock gate = new(), writing = new();
    static readonly Dictionary<(string Tree, MarkKind Kind, string Key), Mark> marks = [];
    static readonly HashSet<(string Tree, MarkKind Kind, string Key)> unsaved = [];
    static string? path;
    static DispatcherTimer? timer;

    /// <summary>A mark was changed; null: another library, so all of them.</summary>
    public static event Action<Mark?>? Changed;

    /// <summary>Why the marks cannot be stored; null when they can.</summary>
    public static string? Problem { get; private set; }

    /// <summary>Reads those of a library; null when there is none.</summary>
    public static void Load(string? library)
    {
        Save();
        lock (gate)
        {
            marks.Clear();
            unsaved.Clear();
            path = library;
            Problem = null;
            if (library != null)
            {
                try
                {
                    foreach (var mark in MarkStore.Read(library))
                        marks[KeyOf(mark)] = mark;
                }
                catch (Exception ex) when (ex is SqliteException or IOException or FormatException or InvalidCastException)
                {
                    Log.Error("The stars and notes cannot be read", ex);
                    Problem = Loc.T("Mark.Error.Read", ex.Message);
                }
            }
        }
        Changed?.Invoke(null);
    }

    static (string, MarkKind, string) KeyOf(Mark mark) => KeyOf(mark.Tree, mark.Kind, mark.Key);

    static (string, MarkKind, string) KeyOf(string tree, MarkKind kind, string key) => (tree, kind, key.ToUpperInvariant());

    public static Mark? Find(string tree, MarkKind kind, string key)
    {
        lock (gate)
            return marks.GetValueOrDefault(KeyOf(tree, kind, key)) is { IsEmpty: false } mark ? mark : null;
    }

    /// <summary>Everything that is marked in a car.</summary>
    public static IReadOnlyList<Mark> Of(string tree)
    {
        lock (gate)
            return marks.Values.Where(m => m.Tree == tree && !m.IsEmpty).ToList();
    }

    public static void Set(string tree, MarkKind kind, string key, string name, bool isStarred, string note)
    {
        var mark = new Mark(tree, kind, key, name, isStarred, note, DateTime.UtcNow);
        lock (gate)
        {
            // What was never marked needs no trace
            if (mark.IsEmpty && !marks.ContainsKey(KeyOf(mark)))
                return;
            marks[KeyOf(mark)] = mark;
            unsaved.Add(KeyOf(mark));
        }
        if (timer == null)
        {
            timer = new DispatcherTimer { Interval = Delay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                // The file can be busy for a moment, with a search for example
                _ = Task.Run(Save);
            };
        }
        timer.Stop();
        timer.Start();
        Changed?.Invoke(mark);
    }

    /// <summary>Writes what is not in the file yet. To be called before the file is copied and when the app ends.</summary>
    public static void Save()
    {
        string? problem = null;
        lock (writing)
        {
            string file;
            List<Mark> changed;
            // Not kept while the file is written: the app would stand still when that takes a while
            lock (gate)
            {
                if (unsaved.Count == 0 || path == null)
                    return;
                file = path;
                changed = unsaved.Select(k => marks[k]).ToList();
            }
            try
            {
                MarkStore.Save(file, changed);
                lock (gate)
                    unsaved.ExceptWith(changed.Where(m => marks.GetValueOrDefault(KeyOf(m)) == m).Select(KeyOf).ToList());
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                // They stay in the list and are tried again with the next change
                Log.Error("The stars and notes cannot be saved", ex);
                problem = Loc.T("Mark.Error.Save", ex.Message);
            }
            if (problem == Problem)
                return;
            Problem = problem;
        }
        ProblemChanged?.Invoke();
    }

    /// <summary>May come from another thread.</summary>
    public static event Action? ProblemChanged;
}
