using System.Text.RegularExpressions;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Tests;

[TestClass]
public sealed class MigratorTests
{
    private static readonly Migration M1 = new(1, "one", "CREATE TABLE a (x INTEGER) STRICT;");
    private static readonly Migration M2 = new(2, "two", "CREATE TABLE b (x INTEGER) STRICT; SELECT 1; INSERT INTO a (x) VALUES (2);");
    private static readonly Migration M3 = new(3, "three", "ALTER TABLE a ADD COLUMN y INTEGER; CREATE TABLE c (x INTEGER) STRICT;");

    private static readonly Migration Broken = new(
        2,
        "broken",
        "CREATE TABLE b (x INTEGER) STRICT; SELECT 1; INSERT INTO nope (x) VALUES (1); CREATE TABLE c (x INTEGER) STRICT;");

    [TestMethod]
    public void Embedded_FromZero_ReachesLatest()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "embedded.db");

        var version = Migrator.Embedded.Migrate(db);

        Assert.AreEqual(Migrator.Embedded.LatestVersion, version);
        Assert.AreEqual(2, Migrator.Embedded.LatestVersion);
        Assert.AreEqual(2L, Sql.UserVersion(db));
        foreach (var table in new[] { "review", "round", "thread", "comment", "meta" })
        {
            Assert.IsTrue(Sql.TableExists(db, table), table);
        }

        using var connection = Sql.OpenRaw(db);
        Assert.MatchesRegex("^[0-9a-f]{12}$", (string)Sql.Scalar(connection, "SELECT value FROM meta WHERE key = 'store_key'")!);
    }

    [TestMethod]
    public void Embedded_FromV1_AddsMetaAndKeepsData()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "v1.db");
        var v1 = Migrator.LoadEmbedded().Where(m => m.Version == 1).ToArray();
        Assert.AreEqual(1, new Migrator(v1).Migrate(db));
        using (var connection = Sql.OpenRaw(db))
        {
            Sql.Exec(connection, "INSERT INTO review (branch, target_branch, created_at) VALUES ('feat', 'main', '2026-11-15T20:52:03.123Z');");
        }

        Assert.AreEqual(2, Migrator.Embedded.Migrate(db));

        using var check = Sql.OpenRaw(db);
        Assert.AreEqual(1L, Sql.Long(check, "SELECT count(*) FROM review"));
        Assert.AreEqual(1L, Sql.Long(check, "SELECT count(*) FROM meta"));
        Assert.MatchesRegex("^[0-9a-f]{12}$", (string)Sql.Scalar(check, "SELECT value FROM meta WHERE key = 'store_key'")!);
    }

    [TestMethod]
    public void Embedded_AreNumberedFromOneWithoutGaps()
    {
        var migrations = Migrator.LoadEmbedded();

        Assert.IsNotEmpty(migrations);
        for (var i = 0; i < migrations.Count; i++)
        {
            Assert.AreEqual(i + 1, migrations[i].Version);
            Assert.IsTrue(Regex.IsMatch(migrations[i].Name, "^[0-9]{4}_[a-z0-9_]+$"), migrations[i].Name);
            Assert.IsFalse(string.IsNullOrWhiteSpace(migrations[i].Script));
        }

        Assert.AreEqual("0001_initial", migrations[0].Name);
        Assert.AreEqual("0002_meta", migrations[1].Name);
    }

    [TestMethod]
    public void FromIntermediateVersion_AppliesOnlyMissing_AndKeepsData()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "m.db");

        Assert.AreEqual(1, new Migrator([M1]).Migrate(db));
        using (var connection = Sql.OpenRaw(db))
        {
            Sql.Exec(connection, "INSERT INTO a (x) VALUES (1);");
        }

        // Re-running M1 would fail (table a exists), so success proves only 2..3 were applied.
        Assert.AreEqual(3, new Migrator([M1, M2, M3]).Migrate(db));

        Assert.AreEqual(3L, Sql.UserVersion(db));
        using var check = Sql.OpenRaw(db);
        CollectionAssert.AreEqual(new[] { "1", "2" }, Sql.Strings(check, "SELECT CAST(x AS TEXT) FROM a ORDER BY x"));
        Assert.AreEqual(1L, Sql.Long(check, "SELECT count(*) FROM pragma_table_info('a') WHERE name = 'y'"));
        Assert.IsTrue(Sql.TableExists(db, "b"));
        Assert.IsTrue(Sql.TableExists(db, "c"));
    }

    [TestMethod]
    public void UpToDate_DoesNothing()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "m.db");
        var migrator = new Migrator([M1, M2]);

        Assert.AreEqual(2, migrator.Migrate(db));
        Assert.AreEqual(2, migrator.Migrate(db));
        Assert.AreEqual(2L, Sql.UserVersion(db));
    }

    [TestMethod]
    public void NewerSchema_Throws_AndLeavesFileUntouched()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "newer.db");
        using (var connection = Sql.OpenRaw(db))
        {
            Sql.Exec(connection, "CREATE TABLE future (x INTEGER); PRAGMA user_version = 99;");
        }

        var sha = Sql.FileSha(db);
        var mtime = File.GetLastWriteTimeUtc(db);

        var ex = Assert.ThrowsExactly<ArvException>(() => Migrator.Embedded.Migrate(db));

        Assert.AreEqual("database schema v99 is newer than this arv supports (v2). Update arv.", ex.Message);
        Assert.AreEqual(sha, Sql.FileSha(db));
        Assert.AreEqual(mtime, File.GetLastWriteTimeUtc(db));
        Assert.AreEqual(99L, Sql.UserVersion(db));
    }

    [TestMethod]
    public void FailureMidMigration_AfterStatementWithResult_RollsBackEverything()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "m.db");
        Assert.AreEqual(1, new Migrator([M1]).Migrate(db));

        Assert.ThrowsExactly<SqliteException>(() => new Migrator([M1, Broken]).Migrate(db));

        Assert.AreEqual(1L, Sql.UserVersion(db));
        Assert.IsTrue(Sql.TableExists(db, "a"));
        Assert.IsFalse(Sql.TableExists(db, "b"));
        Assert.IsFalse(Sql.TableExists(db, "c"));
    }

    [TestMethod]
    public void FailureMidMigration_FromZero_LeavesVersionZeroAndNoTables()
    {
        using var repo = new TempGitRepo();
        var db = Path.Combine(repo.BaseDirectory, "m.db");

        Assert.ThrowsExactly<SqliteException>(() => new Migrator([M1, Broken]).Migrate(db));

        Assert.AreEqual(0L, Sql.UserVersion(db));
        Assert.IsFalse(Sql.TableExists(db, "a"));
        Assert.IsFalse(Sql.TableExists(db, "b"));
    }

    [TestMethod]
    public void Constructor_RejectsGapsAndDuplicates()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new Migrator([M1, M3]));
        Assert.ThrowsExactly<ArgumentException>(() => new Migrator([M2, M3]));
        Assert.ThrowsExactly<ArgumentException>(() => new Migrator([M1, M1]));
    }
}
