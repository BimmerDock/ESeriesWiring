using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Ista;

/// <summary>The current row of a query; only valid until the next one.</summary>
readonly struct Row(SqliteDataReader reader)
{
    public long Long(int column) => reader.GetInt64(column);

    public long? LongOrNull(int column) => reader.IsDBNull(column) ? null : reader.GetInt64(column);

    public string Text(int column) => reader.IsDBNull(column) ? "" : reader.GetString(column);

    public byte[]? Blob(int column) => reader.IsDBNull(column) ? null : reader.GetFieldValue<byte[]>(column);
}

static class RowsExtension
{
    public static IEnumerable<Row> Rows(this SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        // The index of ISTA has millions of rows
        command.CommandTimeout = 0;
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return new Row(reader);
    }
}
