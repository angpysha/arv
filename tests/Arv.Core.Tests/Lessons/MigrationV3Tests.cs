using Arv.Core;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Tests.Lessons;

/// <summary>T002: schema v3 (<c>0003_lessons.sql</c>, specs/007-lessons/data-model.md) and its constraints.</summary>
[TestClass]
public sealed class MigrationV3Tests
{
    private const string Ts = "'2026-11-25T10:00:00.000Z'";
    private const int SqliteConstraint = 19;

    private TempGitRepo repo = null!;
    private ArvStore store = null!;

    [TestInitialize]
    public void Init()
    {
        repo = new TempGitRepo();
        store = ArvStore.Open(RepoLocator.Locate(repo.Root, new Git()));
        using var connection = store.OpenConnection();
        Sql.Exec(connection, $"""
            INSERT INTO review (id, branch, target_branch, created_at) VALUES (1, 'feat', 'main', {Ts});
            INSERT INTO round (id, review_id, number, base_sha, head_sha, tree_hash, summary, created_at)
                VALUES (1, 1, 1, 'b', 'h', 't', 's', {Ts});
            INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, is_lesson)
                VALUES (1, 1, 1, 'src/a.cs', 'new', 3, 5, 'blocking', 1);
            INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, is_lesson)
                VALUES (2, 1, 1, 'src/b.cs', 'new', 1, 1, 'nit', 1);
            """);
    }

    [TestCleanup]
    public void Cleanup()
    {
        store.Dispose();
        repo.Dispose();
    }

    [TestMethod]
    public void FreshStore_IsVersion3_WithLessonProposalTable()
    {
        Assert.AreEqual(3, store.SchemaVersion);
        Assert.AreEqual(3, Migrator.Embedded.LatestVersion);
        Assert.IsTrue(Sql.TableExists(store.DatabasePath, "lesson_proposal"));
    }

    [TestMethod]
    public void MigratingFromV2_KeepsRowsAndAddsTable()
    {
        using var temp = new TempGitRepo();
        var info = RepoLocator.Locate(temp.Root, new Git());
        var path = Path.Combine(info.Root, ".arv", "arv.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Build a v2 database with the first two migrations only.
        var v2 = new Migrator(Migrator.LoadEmbedded().Where(m => m.Version <= 2).ToList());
        Assert.AreEqual(2, v2.Migrate(path));
        using (var raw = Sql.OpenRaw(path))
        {
            Sql.Exec(raw, $"INSERT INTO review (id, branch, target_branch, created_at) VALUES (7, 'x', 'main', {Ts});");
        }

        using var migrated = ArvStore.Open(info);
        Assert.AreEqual(3, migrated.SchemaVersion);
        using var connection = migrated.OpenConnection();
        Assert.AreEqual(7L, Sql.Long(connection, "SELECT id FROM review"));
        Assert.AreEqual(0L, Sql.Long(connection, "SELECT count(*) FROM lesson_proposal"));
    }

    [TestMethod]
    public void ValidRows_AreAccepted()
    {
        Insert("1, 1, 'agent', 'new', 'Title', 'Body', NULL, 'pending', NULL, NULL, NULL, NULL, NULL");
        Insert("1, 1, 'human', 'repeat', NULL, NULL, 'some-lesson', 'rejected', 'too generic', NULL, NULL, NULL, " + Ts);
        Insert("2, 1, 'agent', 'new', 'T', 'B', NULL, 'approved', NULL, 'T2', 'B2', 'a-lesson', " + Ts);
        Insert("2, 1, 'agent', 'repeat', NULL, NULL, 'x-y', 'superseded', NULL, NULL, NULL, NULL, " + Ts);
        Insert("2, 1, 'agent', 'repeat', NULL, NULL, 'x-y', 'withdrawn', NULL, NULL, NULL, NULL, " + Ts);
    }

    [TestMethod]
    [DataRow("'agent', 'new', NULL, 'Body', NULL, 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "new without title")]
    [DataRow("'agent', 'new', 'T', '', NULL, 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "new with empty body")]
    [DataRow("'agent', 'new', 'T', 'B', 'x', 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "new with repeats")]
    [DataRow("'agent', 'repeat', NULL, NULL, NULL, 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "repeat without id")]
    [DataRow("'agent', 'repeat', 'T', NULL, 'x', 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "repeat with title")]
    [DataRow("'robot', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "bad author")]
    [DataRow("'agent', 'old', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, NULL", DisplayName = "bad kind")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'done', NULL, NULL, NULL, NULL, " + Ts, DisplayName = "bad status")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'approved', NULL, 'T', 'B', NULL, " + Ts, DisplayName = "approved without lesson")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, 'l', NULL", DisplayName = "lesson while pending")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'rejected', NULL, NULL, NULL, NULL, " + Ts, DisplayName = "rejected without note")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, " + Ts, DisplayName = "pending with decided_at")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'withdrawn', NULL, NULL, NULL, NULL, NULL", DisplayName = "closed without decided_at")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'approved', NULL, NULL, NULL, 'l', " + Ts, DisplayName = "approved new without approved text")]
    [DataRow("'agent', 'repeat', NULL, NULL, 'x', 'approved', NULL, 'T', 'B', 'x', " + Ts, DisplayName = "approved repeat with approved text")]
    [DataRow("'agent', 'new', 'T', 'B', NULL, 'pending', NULL, 'T', NULL, NULL, NULL", DisplayName = "approved text while pending")]
    public void InvalidRows_AreRejected(string values)
    {
        var ex = Assert.ThrowsExactly<SqliteException>(() => Insert("1, 1, " + values));
        Assert.AreEqual(SqliteConstraint, ex.SqliteErrorCode);
    }

    [TestMethod]
    public void SecondPendingOrApproved_ForOneThread_IsRejected_OtherStatusesRepeat()
    {
        Insert("1, 1, 'agent', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, NULL");
        var pending = Assert.ThrowsExactly<SqliteException>(
            () => Insert("1, 1, 'agent', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, NULL"));
        Assert.AreEqual(SqliteConstraint, pending.SqliteErrorCode);

        Insert("1, 1, 'agent', 'new', 'T', 'B', NULL, 'approved', NULL, 'T', 'B', 'l', " + Ts);
        var approved = Assert.ThrowsExactly<SqliteException>(
            () => Insert("1, 1, 'agent', 'repeat', NULL, NULL, 'l', 'approved', NULL, NULL, NULL, 'l', " + Ts));
        Assert.AreEqual(SqliteConstraint, approved.SqliteErrorCode);

        Insert("1, 1, 'agent', 'new', 'T', 'B', NULL, 'rejected', 'no', NULL, NULL, NULL, " + Ts);
        Insert("1, 1, 'agent', 'new', 'T', 'B', NULL, 'rejected', 'no again', NULL, NULL, NULL, " + Ts);
    }

    [TestMethod]
    public void UnknownThreadOrRound_IsRejected()
    {
        var ex = Assert.ThrowsExactly<SqliteException>(
            () => Insert("99, 1, 'agent', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, NULL"));
        Assert.AreEqual(SqliteConstraint, ex.SqliteErrorCode);
        ex = Assert.ThrowsExactly<SqliteException>(
            () => Insert("1, 99, 'agent', 'new', 'T', 'B', NULL, 'pending', NULL, NULL, NULL, NULL, NULL"));
        Assert.AreEqual(SqliteConstraint, ex.SqliteErrorCode);
    }

    /// <summary>Inserts a proposal; <paramref name="values"/> lists every column after <c>id</c> except <c>created_at</c>.</summary>
    private void Insert(string values)
    {
        using var connection = store.OpenConnection();
        Sql.Exec(connection,
            "INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, repeats, status, note, "
            + $"approved_title, approved_body, lesson, decided_at, created_at) VALUES ({values}, {Ts});");
    }
}
