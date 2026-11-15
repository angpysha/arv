using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Storage;

/// <summary>
/// Binds Microsoft.Data.Sqlite to the platform's own SQLite (R-SQL-1, FR-002a):
/// <c>winsqlite3.dll</c> on Windows, the system <c>libsqlite3</c> elsewhere. Chosen once per process.
/// </summary>
internal static class SqliteProvider
{
    /// <summary>Minimum SQLite version: STRICT tables need 3.37.0.</summary>
    public static readonly Version MinimumVersion = new(3, 37, 0);

    public const int BusyTimeoutMilliseconds = 10000;

    private static readonly Lock Gate = new();
    private static volatile bool initialized;

    public static void EnsureInitialized()
    {
        if (initialized)
        {
            return;
        }

        lock (Gate)
        {
            if (initialized)
            {
                return;
            }

            if (OperatingSystem.IsWindows())
            {
                SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
            }
            else
            {
                SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
            }

            initialized = true;
        }
    }

    /// <summary>
    /// Opens a connection to <paramref name="path"/> (created if missing) without pooling, so the file
    /// is released on dispose, and sets <c>busy_timeout</c> first (R-SQL-2).
    /// </summary>
    public static SqliteConnection OpenConnection(string path)
    {
        EnsureInitialized();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA busy_timeout = " + BusyTimeoutMilliseconds.ToString(CultureInfo.InvariantCulture);
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Throws <see cref="ArvException"/> if the loaded SQLite is older than <see cref="MinimumVersion"/>.</summary>
    public static void EnsureMinimumVersion(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version()";
        var version = (string)command.ExecuteScalar()!;
        if (!IsSupportedVersion(version))
        {
            throw new ArvException(
                $"system SQLite {version} is too old; arv requires {MinimumVersion.ToString(3)} or newer.");
        }
    }

    public static bool IsSupportedVersion(string version)
    {
        var parts = version.Split('.');
        var numbers = new int[3];
        for (var i = 0; i < numbers.Length; i++)
        {
            if (i >= parts.Length)
            {
                break;
            }

            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        return new Version(numbers[0], numbers[1], numbers[2]) >= MinimumVersion;
    }
}
