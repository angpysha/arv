using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>
/// US3: <see cref="ReviewService.Get"/> and <see cref="ReviewService.FindForBranch"/> (FR-035).
/// Reviews, threads and comments are inserted with SQL: thread operations arrive with US4.
/// </summary>
[TestClass]
public sealed class ReviewServiceReadTests
{
    private const string Ts = "2026-01-02T03:04:05.678Z";

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Repo = new TempGitRepo(withInitialCommit: true);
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

        public void Thread(long id, long review, int round, string file, string side, int start, int end, string type, string status, int lesson = 0) => Exec(
            "INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, status, is_lesson) "
            + $"VALUES ({id}, {review}, (SELECT id FROM round WHERE review_id = {review} AND number = {round}), "
            + $"'{file}', '{side}', {start}, {end}, '{type}', '{status}', {lesson})");

        public void Comment(long id, long thread, long review, int round, string author, string body) => Exec(
            "INSERT INTO comment (id, thread_id, round_id, author, body, created_at) "
            + $"VALUES ({id}, {thread}, (SELECT id FROM round WHERE review_id = {review} AND number = {round}), '{author}', '{body}', '{Ts}')");

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    // ---- Get -------------------------------------------------------------------------------

    [TestMethod]
    public void Get_Unknown_IsNotFound()
    {
        using var f = new Fixture();

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.Get(new ReviewId(42)));

        Assert.AreEqual(ReviewErrorKind.NotFound, ex.Kind);
        Assert.AreEqual("review r_42 not found.", ex.Message);
    }

    [TestMethod]
    public void Get_ReturnsReviewRoundsByNumber_ThreadsById_CommentsById()
    {
        using var f = new Fixture();
        f.Review(3, "feature", "open", target: "develop");
        f.Round(3, 2, verdict: "pending", summary: "second");
        f.Round(3, 1, verdict: "changes_requested", summary: "first", note: "fix it");
        f.Thread(7, 3, 1, "src/b.cs", "old", 4, 4, "nit", "resolved", lesson: 1);
        f.Thread(5, 3, 2, "src/a.cs", "new", 41, 48, "blocking", "open");
        f.Comment(30, 5, 3, 2, "agent", "reply");
        f.Comment(20, 5, 3, 2, "human", "first comment");
        f.Comment(25, 7, 3, 1, "human", "nit body");
        f.Comment(40, 7, 3, 2, "agent", "fixed");

        var state = f.Service.Get(new ReviewId(3));

        Assert.AreEqual(new Review(new ReviewId(3), "feature", "develop", ReviewKind.Code, null, ReviewStatus.Open, Ts), state.Review);

        Assert.AreEqual(2, state.Rounds.Count);
        Assert.AreEqual(
            new Round(new ReviewId(3), 1, "base1", "head1", "tree1", "first", Verdict.ChangesRequested, "fix it", Ts),
            state.Rounds[0]);
        Assert.AreEqual(
            new Round(new ReviewId(3), 2, "base2", "head2", "tree2", "second", Verdict.Pending, null, Ts),
            state.Rounds[1]);

        Assert.AreEqual(2, state.Threads.Count);
        var t5 = state.Threads[0];
        Assert.AreEqual(
            new ReviewThread(new ThreadId(5), new ReviewId(3), 2, "src/a.cs", Side.New, 41, 48, ThreadType.Blocking, ThreadStatus.Open, false),
            t5.Thread);
        Assert.AreEqual(2, t5.Comments.Count);
        Assert.AreEqual(new Comment(20, new ThreadId(5), 2, Author.Human, "first comment", Ts), t5.Comments[0]);
        Assert.AreEqual(new Comment(30, new ThreadId(5), 2, Author.Agent, "reply", Ts), t5.Comments[1]);

        var t7 = state.Threads[1];
        Assert.AreEqual(
            new ReviewThread(new ThreadId(7), new ReviewId(3), 1, "src/b.cs", Side.Old, 4, 4, ThreadType.Nit, ThreadStatus.Resolved, true),
            t7.Thread);
        CollectionAssert.AreEqual(new long[] { 25, 40 }, t7.Comments.Select(c => c.Id).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2 }, t7.Comments.Select(c => c.RoundNumber).ToArray());
    }

    [TestMethod]
    public void Get_DoesNotMixInOtherReviews()
    {
        using var f = new Fixture();
        f.Review(1, "feature", "closed");
        f.Round(1, 1);
        f.Thread(1, 1, 1, "x.txt", "new", 1, 1, "question", "open");
        f.Comment(1, 1, 1, 1, "human", "other review");
        f.Review(2, "feature", "open");
        f.Round(2, 1);

        var state = f.Service.Get(new ReviewId(2));

        Assert.AreEqual(1, state.Rounds.Count);
        Assert.AreEqual(0, state.Threads.Count);
    }

    [TestMethod]
    public void Get_AfterSubmit_HasTheRound()
    {
        using var f = new Fixture();
        f.Repo.SwitchNewBranch("feature");
        f.Repo.WriteFile("a.txt", "one\n");
        var submitted = f.Service.Submit("round 1", null);

        var state = f.Service.Get(submitted.Review);

        Assert.AreEqual("feature", state.Review.Branch);
        Assert.AreEqual("main", state.Review.TargetBranch);
        Assert.AreEqual(1, state.Rounds.Single().Number);
        Assert.AreEqual("round 1", state.Rounds[0].Summary);
        Assert.AreEqual(Verdict.Pending, state.Rounds[0].Verdict);
        Assert.AreEqual(0, state.Threads.Count);
    }

    // ---- FindForBranch ---------------------------------------------------------------------

    [TestMethod]
    public void FindForBranch_None_IsNull()
    {
        using var f = new Fixture();
        f.Review(1, "other", "open");

        Assert.IsNull(f.Service.FindForBranch("feature"));
    }

    [TestMethod]
    [DataRow("open")]
    [DataRow("approved")]
    public void FindForBranch_PrefersActiveReview_OverNewerClosedOne(string status)
    {
        using var f = new Fixture();
        f.Review(1, "feature", "closed");
        f.Review(2, "feature", status);
        f.Round(2, 1);
        f.Review(3, "feature", "closed");
        f.Review(4, "other", "open");

        var state = f.Service.FindForBranch("feature");

        Assert.IsNotNull(state);
        Assert.AreEqual(new ReviewId(2), state.Review.Id);
        Assert.AreEqual(1, state.Rounds.Count);
    }

    [TestMethod]
    public void FindForBranch_OnlyClosed_ReturnsHighestId()
    {
        using var f = new Fixture();
        f.Review(5, "feature", "closed");
        f.Review(9, "feature", "closed");
        f.Review(7, "feature", "closed");
        f.Review(12, "other", "closed");

        var state = f.Service.FindForBranch("feature");

        Assert.IsNotNull(state);
        Assert.AreEqual(new ReviewId(9), state.Review.Id);
        Assert.AreEqual(ReviewStatus.Closed, state.Review.Status);
    }

    [TestMethod]
    public void FindForBranch_BranchNameIsExact()
    {
        using var f = new Fixture();
        f.Review(1, "Feature", "open");
        f.Review(2, "feature/sub", "open");

        Assert.IsNull(f.Service.FindForBranch("feature"));
    }
}
