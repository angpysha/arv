using System.ComponentModel;
using System.Diagnostics;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>
/// <see cref="StoreChangeFeed"/> (contracts/core-api-additions.md §2, contracts/events.md, research R-SQL-DV-1).
/// Writes go through <see cref="ReviewService"/> or raw connections: <c>data_version</c> only moves on
/// commits by connections other than the feed's own.
/// </summary>
[TestClass]
public sealed class StoreChangeFeedTests
{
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
        }

        public TempGitRepo Repo { get; }

        public Git Git { get; }

        public RepoInfo Info { get; }

        public ArvStore Store { get; }

        public ReviewService Service { get; }

        private int edits;

        /// <summary>Changes <c>a.txt</c> and submits a new round.</summary>
        public SubmitResult Submit()
        {
            edits++;
            Repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, 10).Select(i => $"line {i} v{edits}\n")));
            var result = Service.Submit($"round {edits}", null);
            Assert.IsFalse(result.Unchanged, "the test expected a new round");
            return result;
        }

        public ThreadView Thread(ReviewId review, int round = 1) =>
            Service.CreateThread(new NewThread(review, round, "a.txt", Side.New, 1, 1, ThreadType.Blocking, "fix", Author.Human));

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    private static StoreChange RoundCreated(ReviewId r, int round) =>
        new(StoreChangeKind.RoundCreated, r, round, null, null, null, null, null, null);

    private static StoreChange CommentCreated(ReviewId r, ThreadId t, long comment) =>
        new(StoreChangeKind.CommentCreated, r, null, t, comment, null, null, null, null);

    private static StoreChange ThreadUpdated(ReviewId r, ThreadId t, ThreadStatus status, bool lesson) =>
        new(StoreChangeKind.ThreadUpdated, r, null, t, null, null, null, status, lesson);

    private static StoreChange VerdictChanged(ReviewId r, int round, Verdict verdict) =>
        new(StoreChangeKind.VerdictChanged, r, round, null, null, null, verdict, null, null);

    private static StoreChange ReviewStatusChanged(ReviewId r, ReviewStatus status) =>
        new(StoreChangeKind.ReviewStatus, r, null, null, null, status, null, null, null);

    private static void AssertChanges(IReadOnlyList<StoreChange> actual, params StoreChange[] expected) =>
        CollectionAssert.AreEqual(expected, actual.ToArray(), "actual: " + string.Join("; ", actual));

    [TestMethod]
    public void Poll_NoChanges_ReturnsEmptyRepeatedly()
    {
        using var f = new Fixture();
        f.Submit();
        using var feed = new StoreChangeFeed(f.Store);

        AssertChanges(feed.Poll());
        AssertChanges(feed.Poll());
        AssertChanges(feed.Poll());
    }

    [TestMethod]
    public void Poll_AfterChangeIsReported_ReturnsEmpty()
    {
        using var f = new Fixture();
        using var feed = new StoreChangeFeed(f.Store);
        var r = f.Submit().Review;

        AssertChanges(feed.Poll(), RoundCreated(r, 1));
        AssertChanges(feed.Poll());
    }

    [TestMethod]
    public void FirstSubmit_GivesRoundCreatedOnly()
    {
        using var f = new Fixture();
        using var feed = new StoreChangeFeed(f.Store);

        var result = f.Submit();

        Assert.IsTrue(result.CreatedReview);
        AssertChanges(feed.Poll(), RoundCreated(result.Review, 1));
    }

    [TestMethod]
    public void SecondSubmit_GivesRoundCreated()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        using var feed = new StoreChangeFeed(f.Store);

        f.Submit();

        AssertChanges(feed.Poll(), RoundCreated(r, 2));
    }

    [TestMethod]
    public void CreateThread_GivesCommentCreatedOnly()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        using var feed = new StoreChangeFeed(f.Store);

        var view = f.Thread(r);

        AssertChanges(feed.Poll(), CommentCreated(r, view.Thread.Id, view.Comments[0].Id));
    }

    [TestMethod]
    public void AddComment_GivesCommentCreated()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        var comment = f.Service.AddComment(t, Author.Agent, "done");

        AssertChanges(feed.Poll(), CommentCreated(r, t, comment.Id));
    }

    [TestMethod]
    public void SetThreadStatus_Resolved_GivesThreadUpdated()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetThreadStatus(t, ThreadStatus.Resolved);

        AssertChanges(feed.Poll(), ThreadUpdated(r, t, ThreadStatus.Resolved, false));
    }

    [TestMethod]
    public void SetLesson_GivesThreadUpdatedWithLesson()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetLesson(t, true);

        AssertChanges(feed.Poll(), ThreadUpdated(r, t, ThreadStatus.Open, true));
    }

    [TestMethod]
    public void SameStatusAgain_GivesNoEvent()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        f.Service.SetThreadStatus(t, ThreadStatus.Resolved);
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetThreadStatus(t, ThreadStatus.Resolved);
        f.Service.SetLesson(t, false);

        AssertChanges(feed.Poll());
    }

    [TestMethod]
    public void ResolvedAndReopenedBetweenPolls_GivesNoEvent()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetThreadStatus(t, ThreadStatus.Resolved);
        f.Service.SetThreadStatus(t, ThreadStatus.Open);

        AssertChanges(feed.Poll());
    }

    [TestMethod]
    public void Approve_GivesReviewStatusThenVerdictChanged()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetVerdict(r, 1, Verdict.Approved, null);

        AssertChanges(
            feed.Poll(),
            ReviewStatusChanged(r, ReviewStatus.Approved),
            VerdictChanged(r, 1, Verdict.Approved));
    }

    [TestMethod]
    public void ChangesRequestedAfterApproved_GivesReviewOpenAndVerdictChanged()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        f.Service.SetVerdict(r, 1, Verdict.Approved, null);
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetVerdict(r, 1, Verdict.ChangesRequested, "more");

        AssertChanges(
            feed.Poll(),
            ReviewStatusChanged(r, ReviewStatus.Open),
            VerdictChanged(r, 1, Verdict.ChangesRequested));
    }

    [TestMethod]
    public void SubmitAfterApproved_GivesReviewOpenAndRoundCreated()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        f.Service.SetVerdict(r, 1, Verdict.Approved, null);
        using var feed = new StoreChangeFeed(f.Store);

        var result = f.Submit();

        Assert.AreEqual(r, result.Review);
        AssertChanges(
            feed.Poll(),
            ReviewStatusChanged(r, ReviewStatus.Open),
            RoundCreated(r, 2));
    }

    [TestMethod]
    public void Close_GivesReviewStatusClosed()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.Close(r);

        AssertChanges(feed.Poll(), ReviewStatusChanged(r, ReviewStatus.Closed));
    }

    [TestMethod]
    public void SeveralChangesBetweenPolls_AreReportedInContractOrder()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t1 = f.Thread(r).Thread.Id;
        var t2 = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        // Deliberately not in contract order.
        var c1 = f.Service.AddComment(t2, Author.Agent, "on t2");
        f.Service.SetLesson(t2, true);
        f.Service.SetThreadStatus(t1, ThreadStatus.Resolved);
        f.Service.SetVerdict(r, 1, Verdict.Approved, null);
        f.Submit();
        var t3 = f.Thread(r, round: 2);
        var c3 = f.Service.AddComment(t1, Author.Human, "on t1");
        f.Service.SetVerdict(r, 2, Verdict.ChangesRequested, null);

        // Review went open → approved → open: net unchanged, so no ReviewStatus.
        // Round 1 verdict pending → approved; round 2 is new, so no VerdictChanged for it.
        AssertChanges(
            feed.Poll(),
            RoundCreated(r, 2),
            VerdictChanged(r, 1, Verdict.Approved),
            ThreadUpdated(r, t1, ThreadStatus.Resolved, false),
            ThreadUpdated(r, t2, ThreadStatus.Open, true),
            CommentCreated(r, t2, c1.Id),
            CommentCreated(r, t3.Thread.Id, t3.Comments[0].Id),
            CommentCreated(r, t1, c3.Id));
        AssertChanges(feed.Poll());
    }

    [TestMethod]
    public void ChangesAcrossReviews_AreOrderedByIdWithinKind()
    {
        using var f = new Fixture();
        var r1 = f.Submit().Review;
        f.Service.Close(r1);
        f.Repo.SwitchNewBranch("other");
        var r2 = f.Submit().Review;
        using var feed = new StoreChangeFeed(f.Store);

        f.Service.SetVerdict(r2, 1, Verdict.Approved, null);
        f.Repo.SwitchNewBranch("third");
        var r3 = f.Submit().Review;

        AssertChanges(
            feed.Poll(),
            ReviewStatusChanged(r2, ReviewStatus.Approved),
            RoundCreated(r3, 1),
            VerdictChanged(r2, 1, Verdict.Approved));
    }

    [TestMethod]
    public void RawWriteFromAnotherConnection_IsDetected()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        using (var other = Sql.OpenRaw(f.Store.DatabasePath))
        {
            Sql.Exec(other, $"UPDATE thread SET status = 'resolved', is_lesson = 1 WHERE id = {t.Value}");
        }

        AssertChanges(feed.Poll(), ThreadUpdated(r, t, ThreadStatus.Resolved, true));
    }

    [TestMethod]
    public void WriteFromAnotherProcess_IsDetected()
    {
        using var f = new Fixture();
        var r = f.Submit().Review;
        var t = f.Thread(r).Thread.Id;
        using var feed = new StoreChangeFeed(f.Store);

        var start = new ProcessStartInfo("sqlite3")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(f.Store.DatabasePath);
        start.ArgumentList.Add($"UPDATE thread SET status = 'resolved' WHERE id = {t.Value};");

        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (Win32Exception)
        {
            Assert.Inconclusive("the sqlite3 command-line tool is not available.");
            return;
        }

        Assert.IsNotNull(process);
        using (process)
        {
            var stderr = process.StandardError.ReadToEnd();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.AreEqual(0, process.ExitCode, stderr);
        }

        AssertChanges(feed.Poll(), ThreadUpdated(r, t, ThreadStatus.Resolved, false));
    }
}
