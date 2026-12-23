using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Library;

public enum MarkKind
{
    Document,
    Component,
}

/// <summary>What the user has added to a document or component: a star, a note or both.</summary>
/// <param name="Tree">The tree of the car, see <see cref="LibraryModel.TreeCode"/>.</param>
/// <param name="Key">The key of the document, or the code of the component.</param>
/// <param name="Name">How it is called, for when the library does not have it any more.</param>
/// <param name="Changed">In UTC. Of two PCs the later change counts.</param>
public sealed record Mark(string Tree, MarkKind Kind, string Key, string Name, bool IsStarred, string Note, DateTime Changed)
{
    /// <summary>Taken back by the user. It is kept: otherwise it would return from the library of the other PC.</summary>
    public bool IsEmpty => !IsStarred && Note.Length == 0;
}

/// <summary>
/// The stars and notes are in the library file itself, so they get to another PC with it. Whatever replaces a library (reading
/// in again, a file from another PC) takes over those of the old one: they are the only thing in it that cannot be made again.
/// </summary>
public static class MarkStore
{
    const string Table = """
        CREATE TABLE IF NOT EXISTS mark (tree TEXT NOT NULL, kind INTEGER NOT NULL, key TEXT NOT NULL COLLATE NOCASE, name TEXT NOT NULL,
            starred INTEGER NOT NULL, note TEXT NOT NULL, changed TEXT NOT NULL, PRIMARY KEY (tree, kind, key)) WITHOUT ROWID;
        """;

    /// <summary>All of them, also those that were taken back.</summary>
    public static IReadOnlyList<Mark> Read(string library)
    {
        using var connection = LibraryFormat.Open(library, SqliteOpenMode.ReadOnly, pooled: false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'mark'";
        if ((long)command.ExecuteScalar()! == 0)
            return [];
        command.CommandText = "SELECT tree, kind, key, name, starred, note, changed FROM mark ORDER BY tree, kind, key";
        using var reader = command.ExecuteReader();
        var marks = new List<Mark>();
        while (reader.Read())
        {
            marks.Add(new Mark(reader.GetString(0), (MarkKind)reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4) != 0, reader.GetString(5),
                DateTime.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }
        return marks;
    }

    public static void Save(string library, IEnumerable<Mark> marks)
    {
        using var connection = LibraryFormat.Open(library, SqliteOpenMode.ReadWrite, pooled: false);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.CommandText = Table;
        command.ExecuteNonQuery();
        command.CommandText = "INSERT OR REPLACE INTO mark VALUES ($tree, $kind, $key, $name, $starred, $note, $changed)";
        foreach (string name in new[] { "$tree", "$kind", "$key", "$name", "$starred", "$note", "$changed" })
            command.Parameters.Add(new SqliteParameter { ParameterName = name });
        foreach (var mark in marks)
        {
            object[] values = [mark.Tree, (int)mark.Kind, mark.Key, mark.Name, mark.IsStarred ? 1 : 0, mark.Note, mark.Changed.ToString("o", CultureInfo.InvariantCulture)];
            for (int i = 0; i < values.Length; i++)
                command.Parameters[i].Value = values[i];
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    /// <summary>Adds the marks of another library to those of this one.</summary>
    public static void Merge(string library, IReadOnlyList<Mark> others)
    {
        if (others.Count == 0)
            return;
        var own = Read(library).ToDictionary(KeyOf);
        var changed = others.Select(o => own.TryGetValue(KeyOf(o), out var mark) ? Join(mark, o) == mark ? null : Join(mark, o) : o).OfType<Mark>().ToList();
        if (changed.Count > 0)
            Save(library, changed);

        static (string, MarkKind, string) KeyOf(Mark mark) => (mark.Tree, mark.Kind, mark.Key.ToUpperInvariant());
    }

    /// <summary>The later one counts. When both PCs have a different note, none of them is lost: the older one goes below, with its date.</summary>
    internal static Mark Join(Mark a, Mark b)
    {
        var (newer, older) = b.Changed > a.Changed ? (b, a) : (a, b);
        if (newer.Note.Length == 0 || older.Note.Length == 0 || newer.Note.Contains(older.Note, StringComparison.Ordinal) || older.Note.Contains(newer.Note, StringComparison.Ordinal))
            return newer;
        return newer with { Note = $"{newer.Note}\n\n[{older.Changed.ToLocalTime():yyyy-MM-dd}] {older.Note}" };
    }

    /// <summary>Those of a file that may not be there or may not be a library at all.</summary>
    internal static IReadOnlyList<Mark> TryRead(string library)
    {
        try
        {
            return File.Exists(library) ? Read(library) : [];
        }
        catch (Exception ex) when (ex is SqliteException or IOException or FormatException or InvalidCastException)
        {
            return [];
        }
    }
}
