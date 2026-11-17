using System.Globalization;
using System.Text;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Tests;

/// <summary><see cref="ReviewService.Reply"/>: comment plus optional resolve in one transaction (research R-REPLY-1, FR-016).</summary>
[TestClass]
public sealed class ReviewServiceReplyTests
{
    /// <summary>A repo on <c>feature</c> with <c>a.txt</c> submitted as round 1 and one open thread on it.</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Repo = new TempGitRepo(withInitialCommit: true);
            Repo.SwitchNewBranch("feature");
            Git = new Git(environment: Repo.GitEnvironment);
            Info = RepoLocator.Locate(Repo.Root, Git);
            Store = ArvStore.Open(Info);
            Service = new ReviewService(Info, Store, Git);

            Repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, 5).Select(i => $"a line {i}\n")));
            Review = Submit("round 1");
            Thread = Service.CreateThread(
                new NewThread(Review, 1, "a.txt", Side.New, 1, 2, ThreadType.Blocking, "please fix", Author.Human)).Thread.Id;
        }

        public TempGitRepo Repo { get; }

        public Git Git { get; }

        public RepoInfo Info { get; }

        public ArvStore Store { get; }

        public ReviewService Service { get; }

        public ReviewId Review { get; }

        public ThreadId Thread { get; }

        public ReviewId Submit(string summary)
        {
            var result = Service.Submit(summary, null);
            Assert.IsFalse(result.Unchanged, "the test expected a new round");
            return result.Review;
        }

        public void Exec(string sql)
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            Sql.Exec(db, sql);
        }

        public long CommentCount()
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            return Sql.Long(db, "SELECT COUNT(*) FROM comment");
        }

        public ThreadView StoredThread() => Service.Get(Review).Threads.Single(t => t.Thread.Id == Thread);

        /// <summary>Every row of the review tables, so a rejection can be shown to change nothing.</summary>
        public string Dump()
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            var text = new StringBuilder();
            foreach (var table in new[] { "review", "round", "thread", "comment" })
            {
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT * FROM {table} ORDER BY id";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    text.Append(table).Append(':');
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        text.Append('|').Append(Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture));
                    }

                    text.Append('\n');
                }
            }

            return text.ToString();
        }

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    /// <summary>Asserts a <see cref="ReviewException"/> of <paramref name="kind"/>, no new comment and an unchanged database.</summary>
    private static ReviewException Rejected(Fixture f, ReviewErrorKind kind, Action action)
    {
        var count = f.CommentCount();
        var before = f.Dump();
        var ex = Assert.ThrowsExactly<ReviewException>(action);
        Assert.AreEqual(kind, ex.Kind, ex.Message);
        Assert.AreEqual(count, f.CommentCount(), "a rejected reply must not add a comment");
        Assert.AreEqual(before, f.Dump(), "a rejected reply must not change the database");
        return ex;
    }

    // ---- accepted ---------------------------------------------------------------------------

    [TestMethod]
    public void Reply_WithResolve_AddsAgentCommentAndResolvesThread()
    {
        using var f = new Fixture();

        var result = f.Service.Reply(f.Thread, Author.Agent, "fixed in round 1", resolve: true);

        Assert.AreEqual(f.Review, result.Review);
        Assert.AreEqual(ThreadStatus.Resolved, result.ThreadStatus);
        Assert.AreEqual(f.Thread, result.Comment.ThreadId);
        Assert.AreEqual(Author.Agent, result.Comment.Author);
        Assert.AreEqual("fixed in round 1", result.Comment.Body);
        Assert.AreEqual(1, result.Comment.RoundNumber);

        var stored = f.StoredThread();
        Assert.AreEqual(ThreadStatus.Resolved, stored.Thread.Status);
        Assert.HasCount(2, stored.Comments);
        Assert.AreEqual(result.Comment, stored.Comments[1]);
    }

    [TestMethod]
    public void Reply_WithoutResolve_OnOpenThread_StaysOpen()
    {
        using var f = new Fixture();

        var result = f.Service.Reply(f.Thread, Author.Agent, "question back", resolve: false);

        Assert.AreEqual(ThreadStatus.Open, result.ThreadStatus);
        var stored = f.StoredThread();
        Assert.AreEqual(ThreadStatus.Open, stored.Thread.Status);
        Assert.AreEqual(result.Comment, stored.Comments[^1]);
    }

    [TestMethod]
    public void Reply_WithoutResolve_OnResolvedThread_StaysResolved()
    {
        using var f = new Fixture();
        f.Service.SetThreadStatus(f.Thread, ThreadStatus.Resolved);

        var result = f.Service.Reply(f.Thread, Author.Agent, "note", resolve: false);

        Assert.AreEqual(ThreadStatus.Resolved, result.ThreadStatus, "the result reports the stored status");
        var stored = f.StoredThread();
        Assert.AreEqual(ThreadStatus.Resolved, stored.Thread.Status);
        Assert.AreEqual(result.Comment, stored.Comments[^1]);
    }

    [TestMethod]
    public void Reply_WithResolve_OnResolvedThread_StaysResolvedAndAddsComment()
    {
        using var f = new Fixture();
        f.Service.SetThreadStatus(f.Thread, ThreadStatus.Resolved);
        var count = f.CommentCount();

        var result = f.Service.Reply(f.Thread, Author.Agent, "again", resolve: true);

        Assert.AreEqual(ThreadStatus.Resolved, result.ThreadStatus);
        Assert.AreEqual(count + 1, f.CommentCount());
        var stored = f.StoredThread();
        Assert.AreEqual(ThreadStatus.Resolved, stored.Thread.Status);
        Assert.AreEqual(result.Comment, stored.Comments[^1]);
    }

    [TestMethod]
    public void Reply_AfterSecondRound_BindsCommentToRound2()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("b.txt", "b\n");
        f.Submit("round 2");

        var result = f.Service.Reply(f.Thread, Author.Agent, "fixed in round 2", resolve: true);

        Assert.AreEqual(2, result.Comment.RoundNumber);
        var stored = f.StoredThread();
        Assert.AreEqual(2, stored.Comments[^1].RoundNumber);
        Assert.AreEqual(1, stored.Thread.RoundNumber, "the anchor never moves");
        Assert.AreEqual(ThreadStatus.Resolved, stored.Thread.Status);
    }

    // ---- rejected ---------------------------------------------------------------------------

    [TestMethod]
    public void Reply_UnknownThread_NotFound()
    {
        using var f = new Fixture();

        var ex = Rejected(f, ReviewErrorKind.NotFound, () => f.Service.Reply(new ThreadId(99), Author.Agent, "x", resolve: true));
        StringAssert.Contains(ex.Message, "t99");
    }

    [TestMethod]
    public void Reply_ClosedReview_Conflict()
    {
        using var f = new Fixture();
        f.Service.Close(f.Review);

        Rejected(f, ReviewErrorKind.Conflict, () => f.Service.Reply(f.Thread, Author.Agent, "fixed", resolve: true));
        Assert.AreEqual(ThreadStatus.Open, f.StoredThread().Thread.Status);
    }

    [TestMethod]
    public void Reply_ClosedReview_ConflictBeatsEmptyBody()
    {
        using var f = new Fixture();
        f.Service.Close(f.Review);

        Rejected(f, ReviewErrorKind.Conflict, () => f.Service.Reply(f.Thread, Author.Agent, "", resolve: true));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow(" \n\t ")]
    public void Reply_EmptyBody_Invalid(string body)
    {
        using var f = new Fixture();

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.Reply(f.Thread, Author.Agent, body, resolve: true));
        Assert.AreEqual("comment body must not be empty.", ex.Message);
        Assert.AreEqual(ThreadStatus.Open, f.StoredThread().Thread.Status);
    }

    [TestMethod]
    public void Reply_UndefinedAuthor_Invalid()
    {
        using var f = new Fixture();

        var ex = Rejected(f, ReviewErrorKind.Invalid, () => f.Service.Reply(f.Thread, (Author)9, "x", resolve: true));
        Assert.AreEqual("author must be 'human' or 'agent'.", ex.Message);
    }

    // ---- atomicity --------------------------------------------------------------------------

    [TestMethod]
    public void Reply_StatusUpdateFails_CommentIsRolledBack()
    {
        using var f = new Fixture();

        // Fault injection at the database level: the status update aborts after the comment insert.
        f.Exec(
            "CREATE TRIGGER fail_resolve BEFORE UPDATE OF status ON thread "
            + "BEGIN SELECT RAISE(ABORT, 'injected failure'); END");
        var count = f.CommentCount();
        var before = f.Dump();

        var ex = Assert.ThrowsExactly<SqliteException>(() => f.Service.Reply(f.Thread, Author.Agent, "fixed", resolve: true));
        StringAssert.Contains(ex.Message, "injected failure");

        Assert.AreEqual(count, f.CommentCount(), "the comment must not outlive a failed status update");
        Assert.AreEqual(before, f.Dump());
        Assert.AreEqual(ThreadStatus.Open, f.StoredThread().Thread.Status);
    }

    [TestMethod]
    public void Reply_WithoutResolve_DoesNotTouchStatus()
    {
        using var f = new Fixture();

        // The same trigger proves a reply without resolve never updates the status column.
        f.Exec(
            "CREATE TRIGGER fail_resolve BEFORE UPDATE OF status ON thread "
            + "BEGIN SELECT RAISE(ABORT, 'injected failure'); END");

        var result = f.Service.Reply(f.Thread, Author.Agent, "note", resolve: false);

        Assert.AreEqual(ThreadStatus.Open, result.ThreadStatus);
        Assert.AreEqual(result.Comment, f.StoredThread().Comments[^1]);
    }
}
