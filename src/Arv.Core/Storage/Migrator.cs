using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Storage;

/// <summary>
/// Brings an arv database to the latest schema version, stored in <c>PRAGMA user_version</c>
/// (FR-020..FR-023, R-SQL-2, R-SQL-3).
/// </summary>
/// <remarks>
/// Adding a migration: create <c>src/Arv.Core/Storage/Migrations/NNNN_&lt;name&gt;.sql</c>, where
/// <c>NNNN</c> is the target schema version (the next number after the last file). Existing files are
/// never edited. Numbers must not repeat or leave gaps; parallel specs agree on the number with the
/// advisor first. Do not put <c>BEGIN</c>/<c>COMMIT</c> or <c>PRAGMA user_version</c> in the script:
/// the migrator runs every pending script in one <c>BEGIN IMMEDIATE</c> transaction and sets the version.
/// </remarks>
internal sealed class Migrator
{
    private const string ResourcePrefix = "Arv.Core.Storage.Migrations.";
    private const string ResourceSuffix = ".sql";

    private static readonly Lazy<Migrator> EmbeddedInstance = new(() => new Migrator(LoadEmbedded()));

    private readonly IReadOnlyList<Migration> migrations;

    /// <param name="migrations">Migrations numbered 1..N without gaps or duplicates (any order).</param>
    public Migrator(IReadOnlyList<Migration> migrations)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        var sorted = migrations.OrderBy(m => m.Version).ToArray();
        if (sorted.Length == 0)
        {
            throw new ArgumentException("at least one migration is required.", nameof(migrations));
        }

        for (var i = 0; i < sorted.Length; i++)
        {
            if (sorted[i].Version != i + 1)
            {
                throw new ArgumentException(
                    $"migrations must be numbered 1..{sorted.Length} without gaps; found v{sorted[i].Version} at position {i + 1}.",
                    nameof(migrations));
            }
        }

        this.migrations = sorted;
    }

    /// <summary>The migrations embedded in Arv.Core.</summary>
    public static Migrator Embedded => EmbeddedInstance.Value;

    public int LatestVersion => migrations[^1].Version;

    /// <summary>Loads <c>Storage/Migrations/NNNN_*.sql</c> resources, ordered by number.</summary>
    public static IReadOnlyList<Migration> LoadEmbedded()
    {
        var assembly = typeof(Migrator).Assembly;
        var result = new List<Migration>();
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                || !resource.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            var name = resource[ResourcePrefix.Length..^ResourceSuffix.Length];
            var underscore = name.IndexOf('_', StringComparison.Ordinal);
            if (underscore <= 0
                || !int.TryParse(name.AsSpan(0, underscore), NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            {
                throw new InvalidOperationException($"migration resource '{resource}' is not named NNNN_<name>.sql.");
            }

            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            result.Add(new Migration(version, name, reader.ReadToEnd()));
        }

        result.Sort((a, b) => a.Version.CompareTo(b.Version));
        return result;
    }

    /// <summary>
    /// Opens (creating if missing) the database at <paramref name="databasePath"/> and applies missing
    /// migrations atomically. Returns the resulting schema version. Nothing is written before the
    /// version check, so a newer or foreign file is left as it was.
    /// </summary>
    public int Migrate(string databasePath)
    {
        using var connection = SqliteProvider.OpenConnection(databasePath);
        SqliteProvider.EnsureMinimumVersion(connection);

        var version = ReadVersion(connection);
        EnsureKnown(version);

        EnableWal(connection);
        Execute(connection, "PRAGMA foreign_keys = ON");
        if (version == LatestVersion)
        {
            return version;
        }

        Execute(connection, "BEGIN IMMEDIATE");
        try
        {
            // Another process may have migrated while we waited for the write lock.
            version = ReadVersion(connection);
            EnsureKnown(version);
            foreach (var migration in migrations)
            {
                if (migration.Version <= version)
                {
                    continue;
                }

                ExecuteScript(connection, migration.Script);
                Execute(connection, "PRAGMA user_version = " + migration.Version.ToString(CultureInfo.InvariantCulture));
                version = migration.Version;
            }

            Execute(connection, "COMMIT");
        }
        catch
        {
            try
            {
                Execute(connection, "ROLLBACK");
            }
            catch (SqliteException)
            {
                // Some errors roll the transaction back by themselves.
            }

            throw;
        }

        return version;
    }

    private void EnsureKnown(int version)
    {
        if (version > LatestVersion)
        {
            throw new ArvException(
                $"database schema v{version} is newer than this arv supports (v{LatestVersion}). Update arv.");
        }
    }

    private static int ReadVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void EnableWal(SqliteConnection connection)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA journal_mode = WAL";
                command.ExecuteScalar();
                return;
            }
            catch (SqliteException e) when (IsBusy(e) && attempt < 50)
            {
                Thread.Sleep(20);
            }
        }
    }

    private static bool IsBusy(SqliteException e) =>
        (e.SqliteErrorCode & 0xFF) is 5 /* SQLITE_BUSY */ or 6 /* SQLITE_LOCKED */;

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Runs a multi-statement script. Never ExecuteNonQuery here: it silently stops at a failing
    /// statement that follows one returning rows (R-SQL-3). ExecuteReader + NextResult surfaces it.
    /// </summary>
    private static void ExecuteScript(SqliteConnection connection, string script)
    {
        using var command = connection.CreateCommand();
        command.CommandText = script;
        using var reader = command.ExecuteReader();
        while (reader.NextResult())
        {
        }
    }
}
