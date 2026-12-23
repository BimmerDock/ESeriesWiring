using System.Globalization;
using System.IO.Compression;
using System.Text;
using ESeriesWiring.Core.Wds;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Library;

/// <summary>The file format of a library: one SQLite file that holds everything read from the WDS editions and ISTA.</summary>
static class LibraryFormat
{
    /// <summary>
    /// Raised when the tables change. An update of the app must not cost the user the library: add a step that converts
    /// the older one, since the WDS folders may be gone by then.
    /// 2: ISTA (the cars a document is for, films, the joint tree). 3: the PDF manuals.
    /// </summary>
    public const int Version = 3;

    /// <summary>What a library gets that has no manuals: older versions of the app can still read it.</summary>
    public const int VersionWithoutManuals = 2;

    /// <summary>The oldest version that can still be read as it is. An import converts it, see <see cref="Added"/>.</summary>
    public const int OldestVersion = 1;

    /// <summary>The joint tree of all editions is stored as a tree of this edition, when there is an ISTA: joining takes a while then.</summary>
    public const int Joint = 0;

    /// <summary>"ESWL" as number: tells our files from other SQLite files.</summary>
    public const int ApplicationId = 0x4553574C;

    /// <summary>The explanation of the symbols is stored like a document of this name, and its pictures like others with this prefix.</summary>
    public const string Legend = "legend/";

    public const string Schema = """
        CREATE TABLE edition (id INTEGER PRIMARY KEY, version TEXT NOT NULL, disc TEXT NOT NULL, date TEXT NOT NULL, language TEXT NOT NULL, imported TEXT NOT NULL);
        CREATE TABLE model (code TEXT NOT NULL, edition INTEGER NOT NULL, position INTEGER NOT NULL, tree TEXT NOT NULL, series TEXT NOT NULL, chassis TEXT NOT NULL,
            first_month TEXT, last_month TEXT, picture BLOB, PRIMARY KEY (code, edition)) WITHOUT ROWID;
        CREATE TABLE tree (code TEXT NOT NULL, edition INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY (code, edition));
        -- A document (SP0000014320…) has one version per edition; identical ones share their content
        CREATE TABLE content (id INTEGER PRIMARY KEY, hash BLOB NOT NULL UNIQUE, title TEXT NOT NULL, data BLOB NOT NULL);
        CREATE TABLE version (doc TEXT NOT NULL COLLATE NOCASE, edition INTEGER NOT NULL, content INTEGER NOT NULL, kind INTEGER NOT NULL, PRIMARY KEY (doc, edition)) WITHOUT ROWID;
        CREATE INDEX version_content ON version (content);
        CREATE TABLE mention (code TEXT NOT NULL, content INTEGER NOT NULL, PRIMARY KEY (code, content)) WITHOUT ROWID;
        CREATE TABLE image (id INTEGER PRIMARY KEY, hash BLOB NOT NULL UNIQUE, data BLOB NOT NULL);
        CREATE TABLE image_version (name TEXT NOT NULL COLLATE NOCASE, edition INTEGER NOT NULL, image INTEGER NOT NULL, PRIMARY KEY (name, edition)) WITHOUT ROWID;
        CREATE TABLE problem (edition INTEGER NOT NULL, file TEXT NOT NULL, message TEXT NOT NULL);
        CREATE VIRTUAL TABLE content_text USING fts5 (title, body, content='', prefix='2 3', tokenize='unicode61');
        -- Every component and document of the merged trees once per tree, for the search across all cars
        CREATE TABLE entry (id INTEGER PRIMARY KEY, tree TEXT NOT NULL, code TEXT, doc TEXT, kind INTEGER NOT NULL, name TEXT NOT NULL);
        CREATE VIRTUAL TABLE entry_text USING fts5 (name, content='', prefix='2 3', tokenize='unicode61');
        """;

    /// <summary>What version 2 has and version 1 had not.</summary>
    public const string Added = """
        -- The cars a document is for (see CarFit), according to ISTA
        CREATE TABLE fit (id INTEGER PRIMARY KEY, data TEXT NOT NULL);
        CREATE TABLE document_fit (doc TEXT NOT NULL COLLATE NOCASE PRIMARY KEY, fit INTEGER NOT NULL) WITHOUT ROWID;
        CREATE TABLE video (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, data BLOB NOT NULL);
        ALTER TABLE entry ADD COLUMN fit INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// The chassis numbers of ISTA: the last seven characters of the first and the last car of each range. Made anew with
    /// each ISTA, and not there without one.
    /// </summary>
    public const string Vins = """
        DROP TABLE IF EXISTS vin;
        DROP TABLE IF EXISTS vin_type;
        CREATE TABLE vin_type (id INTEGER PRIMARY KEY, code TEXT NOT NULL, vin TEXT NOT NULL, gearbox TEXT NOT NULL, chassis TEXT NOT NULL, engine TEXT NOT NULL,
            steering INTEGER NOT NULL, name TEXT NOT NULL);
        CREATE TABLE vin (first TEXT NOT NULL PRIMARY KEY, last TEXT NOT NULL, type INTEGER NOT NULL, month INTEGER NOT NULL) WITHOUT ROWID;
        """;

    /// <summary>Like <see cref="Vins"/>: what the options and control units in the fits are called, and what each type could be ordered with.</summary>
    public const string Equipment = """
        DROP TABLE IF EXISTS equipment;
        DROP TABLE IF EXISTS type_option;
        CREATE TABLE equipment (kind INTEGER NOT NULL, code TEXT NOT NULL, name TEXT NOT NULL, PRIMARY KEY (kind, code)) WITHOUT ROWID;
        CREATE TABLE type_option (type TEXT NOT NULL PRIMARY KEY, month INTEGER NOT NULL, codes TEXT NOT NULL) WITHOUT ROWID;
        """;

    /// <summary>Like <see cref="Vins"/>: the PDF files, whose pages are drawn when they are looked at.</summary>
    public static readonly string Manuals = $"""
        PRAGMA user_version = {Version};
        DROP TABLE IF EXISTS manual;
        CREATE TABLE manual (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, data BLOB NOT NULL);
        """;

    public static SqliteConnection Open(string path, SqliteOpenMode mode, bool pooled = true)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = pooled }.ToString());
        connection.Open();
        return connection;
    }

    public static byte[] Pack(string text, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var target = new MemoryStream();
        using (var brotli = new BrotliStream(target, level))
            brotli.Write(Encoding.UTF8.GetBytes(text));
        return target.ToArray();
    }

    public static string Unpack(byte[] data)
    {
        using var brotli = new BrotliStream(new MemoryStream(data), CompressionMode.Decompress);
        using var reader = new StreamReader(brotli, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>One line per node: depth, kind, code, document, name, edition and (since version 2) fit. Much faster to read than XML or JSON.</summary>
    public static string WriteTree(WdsNode root)
    {
        var text = new StringBuilder();
        Write(root, 0);
        return text.ToString();

        void Write(WdsNode node, int depth)
        {
            text.Append(CultureInfo.InvariantCulture, $"{depth}\t{(int)node.Kind}\t{node.Code}\t{node.DocKey}\t{node.Name}\t{node.Edition}\t{node.Fit}\n");
            foreach (var child in node.Children)
                Write(child, depth + 1);
        }
    }

    /// <param name="edition">The edition the tree is of; in the joint one each node has its own.</param>
    public static WdsNode ReadTree(string text, int edition)
    {
        var path = new List<WdsNode>();
        Span<Range> parts = stackalloc Range[7];
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (line.IsEmpty)
                continue;
            bool hasFit = line.Split(parts, '\t') == parts.Length;
            int depth = int.Parse(line[parts[0]], CultureInfo.InvariantCulture);
            var node = new WdsNode
            {
                Kind = (DocKind)int.Parse(line[parts[1]], CultureInfo.InvariantCulture),
                Code = line[parts[2]].IsEmpty ? null : line[parts[2]].ToString(),
                DocKey = line[parts[3]].IsEmpty ? null : line[parts[3]].ToString(),
                Name = line[parts[4]].ToString(),
                Edition = edition == Joint && hasFit ? int.Parse(line[parts[5]], CultureInfo.InvariantCulture) : edition,
                Fit = hasFit ? int.Parse(line[parts[6]], CultureInfo.InvariantCulture) : 0,
            };
            if (depth > 0)
                path[depth - 1].Children.Add(node);
            path.RemoveRange(depth, path.Count - depth);
            path.Add(node);
        }
        return path[0];
    }
}
