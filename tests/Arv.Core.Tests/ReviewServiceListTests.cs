using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>
/// 003: <see cref="ReviewService.List"/> and <see cref="ReviewService.GetThread"/>
/// (contracts/core-api-additions.md §1). Rows are inserted with SQL where the exact shape matters,
/// and through the service where the real submit / thread flow matters.
/// </summary>
[TestClass]
public sealed class ReviewServiceListTests
{
    private const string Ts = "2026-01-02T03:04:05.678Z";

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

        public void Exec(string sql)
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            Sql.Exec(db, sql);
        }

        public void Review(long id, string branch, string status, string target = "main") => Exec(
            $"INSERT INTO review (id, branch, target_branch, kind, status, created_at) VALUES ({id}, '{branch}', '{target}', 'code', '{status}', '{Ts}')");

        public void Round(long review, int number, string verdict = "pending", string summary = "s", string? note = null) => Exec(
            "INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, verdict, verdict_note, created_at) "
            + $"VALUES ({review}, {number}, 'base{number}', 'head{number}', 'tree{number}', '{summary}', '{verdict}', "
            + (note is null ? "NULL" : $"'{note}'") + $", '{Ts}')");

        public void Thread(long id, long review, int round, string status, string file = "a.txt", string type = "question", int lesson = 0) => Exec(
            "INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, status, is_lesson) "
            + $"VALUES ({id}, {review}, (SELECT id FROM round WHERE review_id = {review} AND number = {round}), "
            + $"'{file}', 'new', 1, 2, '{type}', '{status}', {lesson})");

        public void Comment(long id, long thread, long review, int round, string author, string body) => Exec(
            "INSERT INTO comment (id, thread_id, round_id, author, body, created_at) "
            + $"VALUES ({id}, {thread}, (SELECT id FROM round WHERE review_id = {review} AND number = {round}), '{author}', '{body}', '{Ts}')");

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    // ---- List ------------------------------------------------------------------------------

    [TestMethod]
    public void List_EmptyStore_IsEmpty()
    {
        using var f = new Fixture();

        Assert.AreEqual(0, f.Service.List().Count);
    }

    [TestMethod]
    public void List_OrdersByIdDescending_AndIncludesClosedReviews()
    {
        using var f = new Fixture();
        f.Review(2, "b", "closed");
        f.Round(2, 1);
        f.Review(10, "c", "open");
        f.Round(10, 1);
        f.Review(5, "a", "approved", target: "develop");
        f.Round(5, 1);

        var list = f.Service.List();

        CollectionAssert.AreEqual(new long[] { 10, 5, 2 }, list.Select(s => s.Review.Id.Value).ToArray());
        Assert.AreEqual(
            new Review(new ReviewId(5), "a", "develop", ReviewKind.Code, null, ReviewStatus.Approved, Ts),
            list[1].Review);
        Assert.AreEqual(ReviewStatus.Closed, list[2].Review.Status);
    }

    [TestMethod]
    public void List_LatestRound_IsHighestNumber_WithItsVerdictAndSummary()
    {
        using var f = new Fixture();
        f.Review(1, "feature", "open");
        f.Round(1, 3, verdict: "approved", summary: "third", note: "ok");
        f.Round(1, 1, verdict: "changes_requested", summary: "first", note: "fix");
        f.Round(1, 2, verdict: "changes_requested", summary: "second");
        f.Review(2, "other", "open");
        f.Round(2, 1, summary: "only");

        var list = f.Service.List();

        Assert.AreEqual(
            new Round(new ReviewId(1), 3, "base3", "head3", "tree3", "third", Verdict.Approved, "ok", Ts),
            list[1].LatestRound);
        Assert.AreEqual(
            new Round(new ReviewId(2), 1, "base1", "head1", "tree1", "only", Verdict.Pending, null, Ts),
            list[0].LatestRound);
    }

    [TestMethod]
    public void List_AfterSeveralSubmits_LatestRoundIsTheLastSubmit()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var first = f.Service.Submit("round 1", null);
        f.Repo.WriteFile("a.txt", "two\n");
        f.Service.Submit("round 2", null);
        f.Repo.WriteFile("a.txt", "three\n");
        var third = f.Service.Submit("round 3", null);
        f.Service.SetVerdict(first.Review, 3, Verdict.ChangesRequested, "more");

        var summary = f.Service.List().Single();

        Assert.AreEqual(first.Review, summary.Review.Id);
        Assert.AreEqual("feature", summary.Review.Branch);
        Assert.AreEqual(3, third.Round);
        Assert.AreEqual(3, summary.LatestRound.Number);
        Assert.AreEqual("round 3", summary.LatestRound.Summary);
        Assert.AreEqual(Verdict.ChangesRequested, summary.LatestRound.Verdict);
        Assert.AreEqual("more", summary.LatestRound.VerdictNote);
        Assert.AreEqual(f.Service.Get(first.Review).Rounds[2], summary.LatestRound);
    }

    [TestMethod]
    public void List_OpenThreads_CountsOnlyOpenThreadsOfThatReview()
    {
        using var f = new Fixture();
        f.Review(1, "a", "open");
        f.Round(1, 1);
        f.Round(1, 2);
        f.Thread(1, 1, 1, "open");
        f.Thread(2, 1, 1, "resolved");
        f.Thread(3, 1, 2, "open", type: "blocking", lesson: 1);
        f.Thread(4, 1, 2, "resolved");
        f.Review(2, "b", "closed");
        f.Round(2, 1);
        f.Thread(5, 2, 1, "open");
        f.Review(3, "c", "open");
        f.Round(3, 1);
        f.Thread(6, 3, 1, "resolved");

        var list = f.Service.List();

        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, list.Select(s => s.OpenThreads).ToArray());
    }

    [TestMethod]
    public void List_OpenThreads_FollowsStatusChanges()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\ntwo\n");
        var review = f.Service.Submit("round 1", null).Review;
        var t1 = f.Service.CreateThread(new NewThread(review, 1, "a.txt", Side.New, 1, 1, ThreadType.Question, "q1", Author.Human));
        f.Service.CreateThread(new NewThread(review, 1, "a.txt", Side.New, 2, 2, ThreadType.Nit, "q2", Author.Human));
        Assert.AreEqual(2, f.Service.List().Single().OpenThreads);

        f.Service.SetThreadStatus(t1.Thread.Id, ThreadStatus.Resolved);

        Assert.AreEqual(1, f.Service.List().Single().OpenThreads);
    }

    [TestMethod]
    public void List_ClosedReviewAfterSubmit_IsIncluded()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var review = f.Service.Submit("round 1", null).Review;
        f.Service.Close(review);

        var summary = f.Service.List().Single();

        Assert.AreEqual(review, summary.Review.Id);
        Assert.AreEqual(ReviewStatus.Closed, summary.Review.Status);
        Assert.AreEqual(1, summary.LatestRound.Number);
    }

    // ---- GetThread -------------------------------------------------------------------------

    [TestMethod]
    public void GetThread_ReturnsThreadWithCommentsById()
    {
        using var f = new Fixture();
        f.Review(3, "feature", "open");
        f.Round(3, 1);
        f.Round(3, 2);
        f.Thread(7, 3, 1, "resolved", file: "src/b.cs", type: "nit", lesson: 1);
        f.Thread(8, 3, 2, "open");
        f.Comment(40, 7, 3, 2, "agent", "fixed");
        f.Comment(25, 7, 3, 1, "human", "nit body");
        f.Comment(30, 8, 3, 2, "human", "other thread");

        var view = f.Service.GetThread(new ThreadId(7));

        Assert.AreEqual(
            new ReviewThread(new ThreadId(7), new ReviewId(3), 1, "src/b.cs", Side.New, 1, 2, ThreadType.Nit, ThreadStatus.Resolved, true),
            view.Thread);
        Assert.AreEqual(2, view.Comments.Count);
        Assert.AreEqual(new Comment(25, new ThreadId(7), 1, Author.Human, "nit body", Ts), view.Comments[0]);
        Assert.AreEqual(new Comment(40, new ThreadId(7), 2, Author.Agent, "fixed", Ts), view.Comments[1]);
    }

    [TestMethod]
    public void GetThread_MatchesTheThreadInReviewState()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\ntwo\n");
        var review = f.Service.Submit("round 1", null).Review;
        var created = f.Service.CreateThread(new NewThread(review, 1, "a.txt", Side.New, 1, 2, ThreadType.Blocking, "body", Author.Human));
        f.Service.AddComment(created.Thread.Id, Author.Agent, "reply");
        f.Service.AddComment(created.Thread.Id, Author.Human, "thanks");

        var view = f.Service.GetThread(created.Thread.Id);

        var fromState = f.Service.Get(review).Threads.Single();
        Assert.AreEqual(fromState.Thread, view.Thread);
        CollectionAssert.AreEqual(fromState.Comments.ToArray(), view.Comments.ToArray());
        CollectionAssert.AreEqual(new[] { "body", "reply", "thanks" }, view.Comments.Select(c => c.Body).ToArray());
    }

    [TestMethod]
    public void GetThread_Unknown_IsNotFound()
    {
        using var f = new Fixture();
        f.Review(1, "feature", "open");
        f.Round(1, 1);
        f.Thread(1, 1, 1, "open");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetThread(new ThreadId(42)));

        Assert.AreEqual(ReviewErrorKind.NotFound, ex.Kind);
        Assert.AreEqual("thread t42 not found.", ex.Message);
    }

    // ---- no side effects -------------------------------------------------------------------

    [TestMethod]
    public void ListAndGetThread_DoNotChangeWorkTreeIndexOrRefs()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\ntwo\n");
        var review = f.Service.Submit("round 1", null).Review;
        var thread = f.Service.CreateThread(new NewThread(review, 1, "a.txt", Side.New, 1, 1, ThreadType.Question, "q", Author.Human));
        f.Repo.WriteFile("b.txt", "untracked\n");
        var before = f.Repo.Snapshot();

        f.Service.List();
        f.Service.GetThread(thread.Thread.Id);
        Assert.ThrowsExactly<ReviewException>(() => f.Service.GetThread(new ThreadId(999)));

        Assert.AreEqual(before, f.Repo.Snapshot());
    }
}
