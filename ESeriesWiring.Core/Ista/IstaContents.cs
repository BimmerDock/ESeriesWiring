using System.Collections.Concurrent;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>Reads the texts, pictures and films of ISTA by number. Safe to use from several threads: each has its own connections.</summary>
sealed class IstaContents(IstaSource source) : IDisposable
{
    sealed class Reader(IstaSource source) : IDisposable
    {
        readonly Dictionary<string, SqliteCommand> commands = [];

        public SqliteCommand Command(string database, string sql)
        {
            if (!commands.TryGetValue(database, out var command))
            {
                command = source.Open(database).CreateCommand();
                command.CommandText = sql;
                command.CommandTimeout = 0;
                command.Parameters.Add(new SqliteParameter { ParameterName = "$id" });
                commands[database] = command;
            }
            return command;
        }

        public void Dispose()
        {
            foreach (var command in commands.Values)
            {
                command.Connection!.Dispose();
                command.Dispose();
            }
        }
    }

    readonly ConcurrentBag<Reader> idle = [];

    T With<T>(Func<Reader, T> use)
    {
        if (!idle.TryTake(out var reader))
            reader = new Reader(source);
        try
        {
            return use(reader);
        }
        finally
        {
            idle.Add(reader);
        }
    }

    /// <summary>A page (XML) or diagram (SVG) in English, or in the version for all languages; null when it is missing.</summary>
    public string? ReadText(long id) => With(reader =>
    {
        foreach (string database in new[] { IstaSource.Texts, IstaSource.CommonTexts })
        {
            var command = reader.Command(database, "SELECT data FROM xmlvalueprimitive WHERE xmlvalueprimitive MATCH $id");
            command.Parameters[0].Value = $"id:{id}";
            string? text = command.ExecuteScalar() switch { string s => s, byte[] b => Encoding.UTF8.GetString(b), _ => null };
            if (!string.IsNullOrEmpty(text))
                return text.TrimStart('\uFEFF');
        }
        return null;
    });

    /// <summary>A picture (PNG) or film; null when it is missing.</summary>
    public byte[]? ReadStream(long id) => With(reader =>
    {
        var command = reader.Command(IstaSource.Pictures, "SELECT stream FROM streamdataprimitive WHERE id = $id");
        command.Parameters[0].Value = id;
        return command.ExecuteScalar() is byte[] { Length: > 0 } data ? data : null;
    });

    public void Dispose()
    {
        while (idle.TryTake(out var reader))
            reader.Dispose();
    }
}
