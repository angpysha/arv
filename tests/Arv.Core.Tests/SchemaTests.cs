using Arv.Core;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Tests;

[TestClass]
public sealed class SchemaTests
{
    private const string Ts = "'2026-11-15T20:52:03.123Z'";
    private const int SqliteConstraint = 19;

    private static TempGitRepo repo = null!;
    private static ArvStore store = null!;

    [ClassInitialize]
    public static void ClassInitialize(TestContext context)
    {
        _ = context;
        repo = new TempGitRepo();
        store = ArvStore.Open(RepoLocator.Locate(repo.Root, new Git()));

        // Baseline rows: review 1 ('feat', open) with round 1 and thread 1; review 2 with round 2.
        using var connection = store.OpenConnection();
        Sql.Exec(connection, $"""
            INSERT INTO review (id, branch, target_branch, created_at) VALUES (1, 'feat', 'main', {Ts});
            INSERT INTO review (id, branch, target_branch, created_at) VALUES (2, 'other', 'main', {Ts});
            INSERT INTO round (id, review_id, number, base_sha, head_sha, tree_hash, summary, created_at)
                VALUES (1, 1, 1, 'b', 'h', 't', 's', {Ts});
            INSERT INTO round (id, review_id, number, base_sha, head_sha, tree_hash, summary, created_at)
                VALUES (2, 2, 1, 'b', 'h', 't', 's', {Ts});
            INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type)
                VALUES (1, 1, 1, 'src/a.cs', 'new', 3, 5, 'blocking');
            INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (1, 1, 'human', 'fix', {Ts});
            """);
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        store.Dispose();
        repo.Dispose();
    }

    [TestMethod]
    public void Open_SetsVersionAndWal()
    {
        using var connection = store.OpenConnection();

        Assert.AreEqual(3L, Sql.Long(connection, "PRAGMA user_version"));
        Assert.AreEqual("wal", (string)Sql.Scalar(connection, "PRAGMA journal_mode")!);
        Assert.AreEqual(1L, Sql.Long(connection, "PRAGMA foreign_keys"));
        Assert.AreEqual(10000L, Sql.Long(connection, "PRAGMA busy_timeout"));
        Assert.AreEqual(3, store.SchemaVersion);
    }

    [TestMethod]
    public void Meta_HoldsStoreKey_MatchingStoreProperty()
    {
        using var connection = store.OpenConnection();

        Assert.AreEqual(1L, Sql.Long(connection, "SELECT count(*) FROM meta"));
        Assert.AreEqual(store.StoreKey, (string)Sql.Scalar(connection, "SELECT value FROM meta WHERE key = 'store_key'")!);
        Assert.MatchesRegex("^[0-9a-f]{12}$", store.StoreKey);
    }

    [TestMethod]
    public void StoreKey_IsStableAcrossOpens_AndDiffersBetweenFreshDatabases()
    {
        using var other = new TempGitRepo();
        var otherInfo = RepoLocator.Locate(other.Root, new Git());
        string first;
        using (var a = ArvStore.Open(otherInfo))
        {
            first = a.StoreKey;
        }

        using (var b = ArvStore.Open(otherInfo))
        {
            Assert.AreEqual(first, b.StoreKey);
        }

        Assert.AreNotEqual(store.StoreKey, first);
    }

    [TestMethod]
    [DataRow("review", "id,branch,target_branch,kind,feature,status,created_at")]
    [DataRow("round", "id,review_id,number,base_sha,head_sha,tree_hash,summary,verdict,verdict_note,created_at")]
    [DataRow("thread", "id,review_id,round_id,file,side,line_start,line_end,type,status,is_lesson")]
    [DataRow("comment", "id,thread_id,round_id,author,body,created_at")]
    [DataRow("meta", "key,value")]
    public void Table_IsStrictWithExpectedColumns(string table, string columns)
    {
        using var connection = store.OpenConnection();

        Assert.AreEqual(1L, Sql.Long(connection, $"SELECT strict FROM pragma_table_list WHERE name = '{table}' AND schema = 'main'"));
        var actual = Sql.Strings(connection, $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid");
        Assert.AreEqual(columns, string.Join(',', actual));
    }

    [TestMethod]
    public void ExpectedIndexesExist()
    {
        using var connection = store.OpenConnection();

        var indexes = Sql.Strings(connection, "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_autoindex%' ORDER BY name");
        CollectionAssert.AreEqual(
            new[] { "ix_comment_thread", "ix_lesson_proposal_thread", "ix_thread_review", "ix_thread_round", "ux_lesson_proposal_approved", "ux_lesson_proposal_pending", "ux_review_open_branch" },
            indexes);
    }

    [TestMethod]
    public void Defaults_AreApplied()
    {
        using var connection = store.OpenConnection();

        Assert.AreEqual("code", (string)Sql.Scalar(connection, "SELECT kind FROM review WHERE id = 1")!);
        Assert.AreEqual("open", (string)Sql.Scalar(connection, "SELECT status FROM review WHERE id = 1")!);
        Assert.AreEqual("pending", (string)Sql.Scalar(connection, "SELECT verdict FROM round WHERE id = 1")!);
        Assert.AreEqual("open", (string)Sql.Scalar(connection, "SELECT status FROM thread WHERE id = 1")!);
        Assert.AreEqual(0L, Sql.Long(connection, "SELECT is_lesson FROM thread WHERE id = 1"));
    }

    [TestMethod]
    public void UtcTimestampNow_PassesCreatedAtCheck()
    {
        using var connection = store.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO review (branch, target_branch, status, created_at) VALUES ('ts-check', 'main', 'closed', $ts)";
        command.Parameters.AddWithValue("$ts", UtcTimestamp.Now());

        Assert.AreEqual(1, command.ExecuteNonQuery());
    }

    [TestMethod]
    [DataRow("review status", $"INSERT INTO review (branch, target_branch, status, created_at) VALUES ('x1', 'main', 'merged', {Ts})")]
    [DataRow("review kind", $"INSERT INTO review (branch, target_branch, kind, created_at) VALUES ('x2', 'main', 'docs', {Ts})")]
    [DataRow("review empty branch", $"INSERT INTO review (branch, target_branch, created_at) VALUES ('', 'main', {Ts})")]
    [DataRow("review empty target", $"INSERT INTO review (branch, target_branch, created_at) VALUES ('x3', '', {Ts})")]
    [DataRow("review created_at", "INSERT INTO review (branch, target_branch, created_at) VALUES ('x4', 'main', '2026-11-15 20:52:03')")]
    [DataRow("review created_at without Z", "INSERT INTO review (branch, target_branch, created_at) VALUES ('x5', 'main', '2026-11-15T20:52:03.123')")]
    [DataRow("round verdict", $"INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, verdict, created_at) VALUES (1, 2, 'b', 'h', 't', 's', 'rejected', {Ts})")]
    [DataRow("round number 0", $"INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, created_at) VALUES (1, 0, 'b', 'h', 't', 's', {Ts})")]
    [DataRow("round duplicate number", $"INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, created_at) VALUES (1, 1, 'b', 'h', 't', 's', {Ts})")]
    [DataRow("round FK review", $"INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, created_at) VALUES (999, 1, 'b', 'h', 't', 's', {Ts})")]
    [DataRow("round created_at", "INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, created_at) VALUES (1, 3, 'b', 'h', 't', 's', 'yesterday')")]
    [DataRow("thread side", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, 'a', 'both', 1, 1, 'nit')")]
    [DataRow("thread type", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, 'a', 'new', 1, 1, 'praise')")]
    [DataRow("thread status", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type, status) VALUES (1, 1, 'a', 'new', 1, 1, 'nit', 'done')")]
    [DataRow("thread is_lesson 2", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type, is_lesson) VALUES (1, 1, 'a', 'new', 1, 1, 'nit', 2)")]
    [DataRow("thread line_end < line_start", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, 'a', 'new', 5, 4, 'nit')")]
    [DataRow("thread line_start 0", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, 'a', 'new', 0, 1, 'nit')")]
    [DataRow("thread empty file", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, '', 'new', 1, 1, 'nit')")]
    [DataRow("thread STRICT type", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 1, 'a', 'new', 'abc', 1, 'nit')")]
    [DataRow("thread FK review", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (999, 1, 'a', 'new', 1, 1, 'nit')")]
    [DataRow("thread round of another review", "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type) VALUES (1, 2, 'a', 'new', 1, 1, 'nit')")]
    [DataRow("comment author", $"INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (1, 1, 'bot', 'x', {Ts})")]
    [DataRow("comment empty body", $"INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (1, 1, 'agent', '', {Ts})")]
    [DataRow("comment FK thread", $"INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (999, 1, 'agent', 'x', {Ts})")]
    [DataRow("comment FK round", $"INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (1, 999, 'agent', 'x', {Ts})")]
    [DataRow("comment created_at", "INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES (1, 1, 'agent', 'x', '15.11.2026')")]
    public void InvalidInsert_IsRejectedByConstraint(string name, string sql)
    {
        using var connection = store.OpenConnection();

        var ex = Assert.ThrowsExactly<SqliteException>(() => Sql.Exec(connection, sql), name);
        Assert.AreEqual(SqliteConstraint, ex.SqliteErrorCode & 0xFF, $"{name}: {ex.Message}");
    }

    [TestMethod]
    public void SecondOpenReviewOnSameBranch_IsRejected_ClosedAndApprovedAreAllowed()
    {
        using var connection = store.OpenConnection();
        Sql.Exec(connection, $"INSERT INTO review (branch, target_branch, created_at) VALUES ('dup', 'main', {Ts})");

        var ex = Assert.ThrowsExactly<SqliteException>(
            () => Sql.Exec(connection, $"INSERT INTO review (branch, target_branch, created_at) VALUES ('dup', 'main', {Ts})"));
        Assert.AreEqual(SqliteConstraint, ex.SqliteErrorCode & 0xFF);

        Sql.Exec(connection, $"INSERT INTO review (branch, target_branch, status, created_at) VALUES ('dup', 'main', 'closed', {Ts})");
        Sql.Exec(connection, $"INSERT INTO review (branch, target_branch, status, created_at) VALUES ('dup', 'main', 'approved', {Ts})");
        Assert.AreEqual(3L, Sql.Long(connection, "SELECT count(*) FROM review WHERE branch = 'dup'"));
    }

    [TestMethod]
    public void SqliteVersion_MeetsMinimum()
    {
        using var connection = store.OpenConnection();

        SqliteProvider.EnsureMinimumVersion(connection);
        Assert.IsTrue(SqliteProvider.IsSupportedVersion((string)Sql.Scalar(connection, "SELECT sqlite_version()")!));
    }

    [TestMethod]
    [DataRow("3.37.0", true)]
    [DataRow("3.37.2", true)]
    [DataRow("3.54.1", true)]
    [DataRow("4.0.0", true)]
    [DataRow("3.36.9", false)]
    [DataRow("3.8.11", false)]
    [DataRow("garbage", false)]
    public void IsSupportedVersion(string version, bool expected)
    {
        Assert.AreEqual(expected, SqliteProvider.IsSupportedVersion(version));
    }
}
