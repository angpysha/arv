using System.Security.Cryptography;
using Arv.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Tests.TestSupport;

/// <summary>Small helpers for poking at SQLite files from tests.</summary>
internal static class Sql
{
    /// <summary>A raw connection without arv's PRAGMAs (no pooling, so files are released on dispose).</summary>
    public static SqliteConnection OpenRaw(string path)
    {
        SqliteProvider.EnsureInitialized();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    public static void Exec(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.NextResult())
        {
        }
    }

    public static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    public static long Long(SqliteConnection connection, string sql) => (long)Scalar(connection, sql)!;

    public static List<string> Strings(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read())
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    public static long UserVersion(string path)
    {
        using var connection = OpenRaw(path);
        return Long(connection, "PRAGMA user_version");
    }

    public static bool TableExists(string path, string table)
    {
        using var connection = OpenRaw(path);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", table);
        return (long)command.ExecuteScalar()! == 1;
    }

    public static string FileSha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
