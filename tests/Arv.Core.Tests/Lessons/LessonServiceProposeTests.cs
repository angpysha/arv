using System.Text;
using Arv.Core.Lessons;
using Arv.Core.Repo;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests.Lessons;

/// <summary>T010: <see cref="LessonService.Propose"/>, <see cref="LessonService.ProposeRepeat"/>, <see cref="LessonService.Requests"/> and withdrawal (US1, FR-001…FR-005, FR-014).</summary>
[TestClass]
public sealed class LessonServiceProposeTests
{
    private const string Ts = "'2026-11-25T10:00:00.000Z'";

    private TempGitRepo repo = null!;
    private ArvStore store = null!;
    private ReviewService reviews = null!;
    private LessonService lessons = null!;
    private RepoInfo info = null!;
    private ReviewId review;
    private ThreadId thread;

    [TestInitialize]
    public void Init()
    {
        repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        var git = new Git(environment: repo.GitEnvironment);
        info = RepoLocator.Locate(repo.Root, git);
        store = ArvStore.Open(info);
        reviews = new ReviewService(info, store, git);
        lessons = new LessonService(info, store);

        repo.WriteFile("a.txt", string.Concat(Enumerable.Range(1, 5).Select(i => $"a line {i}\n")));
        review = reviews.Submit("round 1", null).Review;
        thread = NewThread(1, 2, "use ordinal comparison");
        reviews.SetLesson(thread, true);
    }

    [TestCleanup]
    public void Cleanup()
    {
        store.Dispose();
        repo.Dispose();
    }

    private ThreadId NewThread(int start, int end, string body) =>
        reviews.CreateThread(new NewThread(review, 1, "a.txt", Side.New, start, end, ThreadType.Blocking, body, Author.Human)).Thread.Id;

    private List<(string Status, string Kind)> Rows()
    {
        using var db = Sql.OpenRaw(store.DatabasePath);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT status, kind FROM lesson_proposal ORDER BY id";
        using var reader = command.ExecuteReader();
        var rows = new List<(string, string)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        return rows;
    }

    private void Exec(string sql)
    {
        using var db = Sql.OpenRaw(store.DatabasePath);
        Sql.Exec(db, sql);
    }

    private void WriteLesson(string id, string title)
    {
        var model = LessonFile.CreateNew(
            title, "Body", new LessonOccurrence("2026-11-25", store.StoreKey, review, thread, "feature", "a.txt", 1, 2));
        new LessonDirectory(info.Root).WriteAtomic(id, LessonFile.Render(model));
    }

    [TestMethod]
    public void Propose_RecordsPendingNewProposal_OfLatestRound()
    {
        repo.WriteFile("a.txt", "changed\n");
        reviews.Submit("round 2", null);

        var p = lessons.Propose(thread, Author.Agent, "  Compare strings ordinally  ", "Line one\r\nLine two");

        Assert.AreEqual(thread, p.Thread);
        Assert.AreEqual(review, p.Review);
        Assert.AreEqual(2, p.RoundNumber);
        Assert.AreEqual(Author.Agent, p.Author);
        Assert.AreEqual(LessonProposalKind.New, p.Kind);
        Assert.AreEqual(LessonProposalStatus.Pending, p.Status);
        Assert.AreEqual("Compare strings ordinally", p.Title);
        Assert.AreEqual("Line one\nLine two", p.Body);
        Assert.IsNull(p.Repeats);
        Assert.IsNull(p.DecidedAt);
    }

    [TestMethod]
    public void Propose_Again_SupersedesPending()
    {
        lessons.Propose(thread, Author.Agent, "First", "one");
        var second = lessons.Propose(thread, Author.Agent, "Second", "two");

        Assert.AreEqual("Second", second.Title);
        CollectionAssert.AreEqual(new[] { ("superseded", "new"), ("pending", "new") }, Rows());
    }

    [TestMethod]
    public void ProposeRepeat_OfExistingLesson_IsPendingRepeat()
    {
        WriteLesson("compare-strings", "Compare strings");

        var p = lessons.ProposeRepeat(thread, Author.Agent, "compare-strings");

        Assert.AreEqual(LessonProposalKind.Repeat, p.Kind);
        Assert.AreEqual("compare-strings", p.Repeats);
        Assert.IsNull(p.Title);
        Assert.IsNull(p.Body);
    }

    [TestMethod]
    public void ProposeRepeat_MissingBrokenOrMalformed_IsInvalid_AndWritesNothing()
    {
        var missing = Assert.ThrowsExactly<ReviewException>(() => lessons.ProposeRepeat(thread, Author.Agent, "nope"));
        Assert.AreEqual(ReviewErrorKind.Invalid, missing.Kind);
        Assert.AreEqual("lesson 'nope' not found. Run 'arv lesson list'.", missing.Message);

        Directory.CreateDirectory(Path.Combine(info.Root, ".arv", "lessons"));
        File.WriteAllText(Path.Combine(info.Root, ".arv", "lessons", "broken.md"), "no front matter\n", new UTF8Encoding(false));
        var broken = Assert.ThrowsExactly<ReviewException>(() => lessons.ProposeRepeat(thread, Author.Agent, "broken"));
        Assert.AreEqual(ReviewErrorKind.Invalid, broken.Kind);
        StringAssert.StartsWith(broken.Message, "lesson file .arv/lessons/broken.md cannot be read: ");

        var malformed = Assert.ThrowsExactly<ReviewException>(() => lessons.ProposeRepeat(thread, Author.Agent, "Bad_Id"));
        Assert.AreEqual("invalid lesson id 'Bad_Id' (expected lowercase letters, digits and '-').", malformed.Message);

        Assert.AreEqual(0, Rows().Count);
    }

    [TestMethod]
    public void Propose_ThreadErrors_HaveKindsAndTexts()
    {
        var notFound = Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(new ThreadId(99), Author.Agent, "T", "B"));
        Assert.AreEqual(ReviewErrorKind.NotFound, notFound.Kind);
        Assert.AreEqual("thread t99 not found.", notFound.Message);

        var unmarked = NewThread(3, 3, "not a lesson");
        var invalid = Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(unmarked, Author.Agent, "T", "B"));
        Assert.AreEqual(ReviewErrorKind.Invalid, invalid.Kind);
        Assert.AreEqual($"thread {unmarked.Format()} is not marked as a lesson. The human marks lessons in the UI.", invalid.Message);

        Assert.AreEqual(0, Rows().Count);
    }

    [TestMethod]
    public void Propose_ClosedReview_IsConflict()
    {
        reviews.Close(review);

        var ex = Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(thread, Author.Agent, "T", "B"));
        Assert.AreEqual(ReviewErrorKind.Conflict, ex.Kind);
        Assert.AreEqual($"review {review.Format()} is closed; it cannot be changed.", ex.Message);
        Assert.AreEqual(0, lessons.Requests(review).Count, "a closed review asks for no proposals");
    }

    [TestMethod]
    public void Propose_AfterApproval_IsInvalid()
    {
        Exec("INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, status, approved_title, approved_body, "
            + $"lesson, created_at, decided_at) VALUES ({thread.Value}, 1, 'agent', 'new', 'T', 'B', 'approved', 'T', 'B', 'x-y', {Ts}, {Ts});");

        var ex = Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(thread, Author.Agent, "T2", "B2"));
        Assert.AreEqual(ReviewErrorKind.Invalid, ex.Kind);
        Assert.AreEqual($"the lesson of thread {thread.Format()} is already approved as x-y.", ex.Message);
        Assert.AreEqual(0, lessons.Requests(review).Count);
    }

    [TestMethod]
    [DataRow("", "body", LessonText.TitleError, DisplayName = "empty title")]
    [DataRow("   ", "body", LessonText.TitleError, DisplayName = "blank title")]
    [DataRow("two\nlines", "body", LessonText.TitleError, DisplayName = "multi-line title")]
    [DataRow("title", "", LessonText.BodyError, DisplayName = "empty body")]
    [DataRow("title", " \n\t", LessonText.BodyError, DisplayName = "blank body")]
    public void Propose_TextOutOfLimits_IsInvalid(string title, string body, string message)
    {
        var ex = Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(thread, Author.Agent, title, body));
        Assert.AreEqual(ReviewErrorKind.Invalid, ex.Kind);
        Assert.AreEqual(message, ex.Message);
        Assert.AreEqual(0, Rows().Count);
    }

    [TestMethod]
    public void Propose_LengthLimits_AreInclusive()
    {
        lessons.Propose(thread, Author.Agent, new string('t', 120), new string('b', 4000));
        Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(thread, Author.Agent, new string('t', 121), "b"));
        Assert.ThrowsExactly<ReviewException>(() => lessons.Propose(thread, Author.Agent, "t", new string('b', 4001)));
        Assert.AreEqual(1, Rows().Count);
    }

    [TestMethod]
    public void Requests_ListsMarkedThreadsWithoutPendingOrApproved_WithLastRejectedNote()
    {
        var second = NewThread(3, 4, "second");
        reviews.SetLesson(second, true);
        _ = NewThread(5, 5, "not marked");

        CollectionAssert.AreEqual(new[] { thread, second }, lessons.Requests(review).Select(r => r.Thread.Thread.Id).ToArray());
        Assert.IsTrue(lessons.Requests(review).All(r => r.Note is null));

        lessons.Propose(thread, Author.Agent, "T", "B");
        CollectionAssert.AreEqual(new[] { second }, lessons.Requests(review).Select(r => r.Thread.Thread.Id).ToArray());

        Exec($"UPDATE lesson_proposal SET status = 'rejected', note = 'too generic', decided_at = {Ts} WHERE thread_id = {thread.Value};");
        var requests = lessons.Requests(review);
        Assert.AreEqual(2, requests.Count);
        Assert.AreEqual(thread, requests[0].Thread.Thread.Id);
        Assert.AreEqual("too generic", requests[0].Note);
        Assert.AreEqual("use ordinal comparison", requests[0].Thread.Comments[0].Body);
    }

    [TestMethod]
    public void Requests_UnknownReview_IsNotFound()
    {
        var ex = Assert.ThrowsExactly<ReviewException>(() => lessons.Requests(new ReviewId(42)));
        Assert.AreEqual(ReviewErrorKind.NotFound, ex.Kind);
    }

    [TestMethod]
    public void Unmark_WithdrawsPending_AndRemarkWaitsAgain()
    {
        lessons.Propose(thread, Author.Agent, "T", "B");

        reviews.SetLesson(thread, false);

        CollectionAssert.AreEqual(new[] { ("withdrawn", "new") }, Rows());
        Assert.AreEqual(0, lessons.Requests(review).Count);

        reviews.SetLesson(thread, true);
        CollectionAssert.AreEqual(new[] { thread }, lessons.Requests(review).Select(r => r.Thread.Thread.Id).ToArray());
    }

    [TestMethod]
    public void Unmark_KeepsApproved()
    {
        Exec("INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, status, approved_title, approved_body, "
            + $"lesson, created_at, decided_at) VALUES ({thread.Value}, 1, 'agent', 'new', 'T', 'B', 'approved', 'T', 'B', 'x-y', {Ts}, {Ts});");

        reviews.SetLesson(thread, false);

        CollectionAssert.AreEqual(new[] { ("approved", "new") }, Rows());
    }

    [TestMethod]
    public void Current_PrefersPendingThenApprovedThenNewest()
    {
        var p1 = Proposal(1, LessonProposalStatus.Rejected);
        var p2 = Proposal(2, LessonProposalStatus.Withdrawn);
        Assert.AreEqual(2, LessonService.CurrentOf([p1, p2])[thread].Id);

        var p3 = Proposal(3, LessonProposalStatus.Approved);
        var p4 = Proposal(4, LessonProposalStatus.Rejected);
        Assert.AreEqual(3, LessonService.CurrentOf([p1, p3, p4])[thread].Id);

        var p5 = Proposal(5, LessonProposalStatus.Pending);
        Assert.AreEqual(5, LessonService.CurrentOf([p5, p3, p4])[thread].Id);
        Assert.AreEqual(0, LessonService.CurrentOf([]).Count);
    }

    private LessonProposal Proposal(long id, LessonProposalStatus status) => new(
        id, thread, review, 1, Author.Agent, LessonProposalKind.New, "T", "B", null, status, null, null, null, null,
        "2026-11-25T10:00:00.000Z", null);
}
