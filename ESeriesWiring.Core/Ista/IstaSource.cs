using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>
/// A BMW ISTA on disk, installed or only unpacked: the folder that holds "SQLiteDBs" and "TesterGui". It is only read,
/// and does not have to run.
/// </summary>
/// <param name="Missing">The databases that the import needs and that are not there.</param>
public sealed partial record IstaSource(string Root, string Version, string Date, IReadOnlyList<string> Missing)
{
    /// <summary>The edition number of ISTA in the library: it is newer than every WDS.</summary>
    public const int Edition = 100;

    internal const string Index = "DiagDocDb", Texts = "xmlvalueprimitive_ENGB", CommonTexts = "xmlvalueprimitive_OTHER", Pictures = "streamdataprimitive_OTHER";

    public bool IsComplete => Missing.Count == 0;

    static readonly EnumerationOptions Visible = new() { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true };

    /// <summary>
    /// Every ISTA in or below a folder; complete and newer ones first. It lies deep ("BMW\ISPI\TRIC\ISTA"): folders
    /// with such a name are searched further down than others.
    /// </summary>
    public static IReadOnlyList<IstaSource> Find(string folder, int depth)
    {
        var found = new List<IstaSource>();
        Search(folder, depth, 0);
        return Best(found);

        void Search(string place, int left, int level)
        {
            if (TryOpen(place) is { } source)
            {
                found.Add(source);
                return;
            }
            if (left == 0 || level > 12)
                return;
            try
            {
                foreach (string below in Directory.EnumerateDirectories(place, "*", Visible))
                    Search(below, TypicalName().IsMatch(Path.GetFileName(below)) ? Math.Max(left - 1, 4) : left - 1, level + 1);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // System folders of a drive
            }
        }
    }

    public static IReadOnlyList<IstaSource> Best(IEnumerable<IstaSource> sources) =>
        sources.DistinctBy(s => s.Root, StringComparer.OrdinalIgnoreCase).OrderByDescending(s => s.IsComplete)
            .ThenByDescending(s => System.Version.TryParse(s.Version, out var v) ? v : new Version()).ToList();

    public static IstaSource? TryOpen(string folder)
    {
        // The folder with the databases itself was chosen
        if (File.Exists(Path.Combine(folder, Index + ".sqlite")))
            folder = Path.GetDirectoryName(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)) ?? folder;
        if (!File.Exists(Path.Combine(folder, "SQLiteDBs", Index + ".sqlite")))
            return null;
        var missing = new[] { Texts, CommonTexts, Pictures }.Where(n => !File.Exists(Path.Combine(folder, "SQLiteDBs", n + ".sqlite"))).ToList();
        var source = new IstaSource(folder, "", "", missing);
        try
        {
            using var index = source.Open(Index);
            foreach (var row in index.Rows("SELECT VERSION, CREATIONDATE FROM RG_VERSION WHERE SUBSYSTEM = 'DATABASE'"))
            {
                string date = row.Text(1);
                return source with { Version = row.Text(0), Date = date.Length >= 7 ? $"{date[5..7]}/{date[..4]}" : date };
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            // Something else of that name, or a copy that has broken off
        }
        return source with { Missing = [Index, .. missing] };
    }

    /// <summary>Opens one of the databases for reading.</summary>
    internal SqliteConnection Open(string name)
    {
        SplitFiles.Register();
        string file = Path.GetFullPath(Path.Combine(Root, "SQLiteDBs", name + ".sqlite"));
        string address = string.Join('/', file.Split('\\', '/').Select((part, i) => i == 0 ? part : Uri.EscapeDataString(part)));
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = $"file:///{address}?vfs={SplitFiles.Name}&immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            if (IsEncrypted(file))
            {
                // ISTA opens its index with the public name of its own program file; it is read from the user's copy
                byte[] token = AssemblyName.GetAssemblyName(Path.Combine(Root, "TesterGui", "bin", "Release", "ISTAGUI.exe")).GetPublicKeyToken() ?? [];
                Execute(connection, "PRAGMA cipher = 'rc4'");
                Execute(connection, $"PRAGMA key = '{Convert.ToHexString(token)}'");
            }
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    [GeneratedRegex("BMW|ISTA|ISPI|TRIC|Rheingold", RegexOptions.IgnoreCase)]
    private static partial Regex TypicalName();

    static bool IsEncrypted(string file)
    {
        byte[] start = new byte[15];
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && Encoding.ASCII.GetString(start) != "SQLite format 3";
    }

    static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
