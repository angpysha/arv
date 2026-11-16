using Microsoft.Data.Sqlite;

namespace Arv.Core.Storage;

/// <summary>
/// The per-worktree store <c>&lt;root&gt;/.arv/arv.db</c> (contracts/extension-points.md §4).
/// <see cref="Open"/> creates <c>.arv/</c> and its <c>.gitignore</c> when missing and migrates the database.
/// </summary>
public sealed class ArvStore : IDisposable
{
    public const string DirectoryName = ".arv";
    public const string DatabaseFileName = "arv.db";

    internal const string GitignoreContent = "arv.db\narv.db-wal\narv.db-shm\n";

    private ArvStore(string databasePath, int schemaVersion)
    {
        DatabasePath = databasePath;
        SchemaVersion = schemaVersion;
        StoreKey = ReadStoreKey();
    }

    public string DatabasePath { get; }

    public int SchemaVersion { get; }

    /// <summary>
    /// 12 lowercase hex characters generated once by migration 0002 and stable for the life of the
    /// database file; names the store's snapshot refs <c>refs/arv/&lt;store_key&gt;/...</c> (research R-REF-1).
    /// </summary>
    public string StoreKey { get; }

    public static ArvStore Open(RepoInfo repo) => Open(repo, Migrator.Embedded);

    internal static ArvStore Open(RepoInfo repo, Migrator migrator)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(migrator);

        var arvDirectory = Path.Combine(repo.Root, DirectoryName);
        PrepareDirectory(arvDirectory);

        var databasePath = Path.Combine(arvDirectory, DatabaseFileName);
        try
        {
            return new ArvStore(databasePath, migrator.Migrate(databasePath));
        }
        catch (SqliteException e) when ((e.SqliteErrorCode & 0xFF) is SqliteNotADatabase or SqliteCorrupt)
        {
            var reason = (e.SqliteErrorCode & 0xFF) == SqliteNotADatabase
                ? "file is not a database"
                : "database disk image is malformed";
            throw new ArvException($"'{databasePath}' is not a valid arv database: {reason}.", e);
        }
    }

    /// <summary>A new connection with <c>foreign_keys = ON</c> and <c>busy_timeout = 10000</c>; the caller disposes it.</summary>
    public SqliteConnection OpenConnection()
    {
        var connection = SqliteProvider.OpenConnection(DatabasePath);
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys = ON";
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Connections are not pooled and are owned by callers, so there is nothing to release yet.</summary>
    public void Dispose()
    {
    }

    private string ReadStoreKey()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM meta WHERE key = 'store_key'";
        var value = command.ExecuteScalar() as string;
        if (value is null || value.Length != 12 || !value.All(char.IsAsciiHexDigitLower))
        {
            throw new ArvException($"'{DatabasePath}' is not a valid arv database: missing or malformed store_key.");
        }

        return value;
    }

    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private static void PrepareDirectory(string arvDirectory)
    {
        try
        {
            if (File.Exists(arvDirectory))
            {
                throw new ArvException($"cannot use '{arvDirectory}': not a directory.");
            }

            Directory.CreateDirectory(arvDirectory);
            WriteGitignoreIfMissing(Path.Combine(arvDirectory, ".gitignore"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArvException($"cannot use '{arvDirectory}': {e.Message.TrimEnd('.')}.", e);
        }
    }

    private static void WriteGitignoreIfMissing(string path)
    {
        if (File.Exists(path))
        {
            return;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream);
            writer.Write(GitignoreContent);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Created concurrently by another opener: keep theirs.
        }
    }
}
