using Arv.Core.Lessons;
using Arv.Core.Repo;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests.Lessons;

/// <summary>T022: <see cref="LessonService.AuthorAndApprove"/> and <see cref="LessonService.AuthorRepeatAndApprove"/> (US5).</summary>
[TestClass]
public sealed class LessonServiceAuthorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 9, 30, 0, TimeSpan.Zero);

    private TempGitRepo repo = null!;
    private ArvStore store = null!;
    private ReviewService reviews = null!;
    private LessonService lessons = null!;
    private LessonDirectory directory = null!;
    private ReviewId review;
    private ThreadId thread;

    [TestInitialize]
    public void Init()
    {
        repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        store = ArvStore.Open(info);
        reviews = new ReviewService(info, store, git);
        lessons = new LessonService(info, store, new FixedTime());
        directory = new LessonDirectory(info.Root);

        repo.WriteFile("src/a.txt", string.Concat(Enumerable.Range(1, 9).Select(i => $"a line {i}\n")));
        review = reviews.Submit("round 1", null).Review;
        thread = MarkedThread(3, 5);
    }

    [TestCleanup]
    public void Cleanup()
    {
        store.Dispose();
        repo.Dispose();
    }

    private ThreadId MarkedThread(int start, int end, bool marked = true)
    {
        var id = reviews.CreateThread(
            new NewThread(review, 1, "src/a.txt", Side.New, start, end, ThreadType.Blocking, "compare ordinally", Author.Human)).Thread.Id;
        if (marked)
        {
            reviews.SetLesson(id, true);
        }

        return id;
    }

    private string LessonText(string id) => File.ReadAllText(Path.Combine(directory.Path, id + ".md"));

    private string[] LessonFiles() =>
        Directory.Exists(directory.Path)
            ? Directory.GetFiles(directory.Path).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray()
            : [];

    private List<LessonProposal> Proposals()
    {
        using var connection = store.OpenConnection();
        return LessonRepository.ListForReview(connection, review);
    }

    private string Occurrence(ThreadId t, string lines) =>
        $"- 2026-11-26 {store.StoreKey}/{review.Format()}/{t.Format()} feature src/a.txt:{lines}";

    private static void AssertInvalid(Action action, string message)
    {
        var e = Assert.ThrowsExactly<ReviewException>(action);
        Assert.AreEqual(ReviewErrorKind.Invalid, e.Kind);
        Assert.AreEqual(message, e.Message);
    }

    [TestMethod]
    public void AuthorAndApprove_WithoutProposal_WritesTheFile_ByTheHuman() // US5-1
    {
        var p = lessons.AuthorAndApprove(thread, " Compare strings ordinally ", "Pass Ordinal.");

        Assert.AreEqual(Author.Human, p.Author);
        Assert.AreEqual(LessonProposalKind.New, p.Kind);
        Assert.AreEqual(LessonProposalStatus.Approved, p.Status);
        Assert.AreEqual("compare-strings-ordinally", p.Lesson);
        Assert.AreEqual("Compare strings ordinally", p.ApprovedTitle);
        Assert.AreEqual("Pass Ordinal.", p.ApprovedBody);
        Assert.AreEqual("2026-11-26T09:30:00.000Z", p.DecidedAt);
        Assert.AreEqual(
            "---\ntitle: Compare strings ordinally\ncount: 1\ncreated: 2026-11-26\nupdated: 2026-11-26\n---\n\n"
            + "Pass Ordinal.\n\n## Occurrences\n\n" + Occurrence(thread, "3-5") + "\n",
            LessonText("compare-strings-ordinally"));
        Assert.HasCount(1, Proposals());
    }

    [TestMethod]
    public void AuthorAndApprove_OverAgentProposal_SupersedesIt() // US5-2
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Agent text");

        var p = lessons.AuthorAndApprove(thread, "Compare strings ordinally", "Human text");

        CollectionAssert.AreEqual(
            new[] { (Author.Agent, LessonProposalStatus.Superseded), (Author.Human, LessonProposalStatus.Approved) },
            Proposals().Select(x => (x.Author, x.Status)).ToArray());
        Assert.AreEqual(p.Id, lessons.Current(review)[thread].Id);
        CollectionAssert.AreEqual(new[] { "compare-strings-ordinally.md" }, LessonFiles());
        StringAssert.Contains(LessonText("compare-strings-ordinally"), "\n\nHuman text\n\n");
    }

    [TestMethod]
    public void AuthorRepeatAndApprove_RaisesTheCount_ByTheHuman()
    {
        var lesson = lessons.AuthorAndApprove(thread, "Compare strings ordinally", "Pass Ordinal.").Lesson!;
        var repeat = MarkedThread(8, 9);
        lessons.Propose(repeat, Author.Agent, "Something else", "Agent text");

        var p = lessons.AuthorRepeatAndApprove(repeat, lesson);

        Assert.AreEqual(Author.Human, p.Author);
        Assert.AreEqual(LessonProposalKind.Repeat, p.Kind);
        Assert.AreEqual(lesson, p.Repeats);
        Assert.AreEqual(lesson, p.Lesson);
        CollectionAssert.AreEqual(new[] { "compare-strings-ordinally.md" }, LessonFiles());
        Assert.AreEqual(
            "---\ntitle: Compare strings ordinally\ncount: 2\ncreated: 2026-11-26\nupdated: 2026-11-26\n---\n\nPass Ordinal.\n\n"
            + "## Occurrences\n\n" + Occurrence(thread, "3-5") + "\n" + Occurrence(repeat, "8-9") + "\n",
            LessonText(lesson));
        Assert.AreEqual(
            LessonProposalStatus.Superseded,
            Proposals().Single(x => x.Thread == repeat && x.Author == Author.Agent).Status);
    }

    [TestMethod]
    public void AuthorAndApprove_WhenAlreadyApproved_IsInvalid_AndChangesNothing()
    {
        lessons.AuthorAndApprove(thread, "Compare strings ordinally", "Pass Ordinal.");
        var before = LessonText("compare-strings-ordinally");

        AssertInvalid(
            () => lessons.AuthorAndApprove(thread, "Another", "Text"),
            "the lesson of thread t1 is already approved as compare-strings-ordinally.");
        Assert.AreEqual(before, LessonText("compare-strings-ordinally"));
        Assert.HasCount(1, Proposals());
    }

    [TestMethod]
    public void AuthorAndApprove_UnmarkedThread_IsInvalid()
    {
        var unmarked = MarkedThread(1, 1, marked: false);

        AssertInvalid(
            () => lessons.AuthorAndApprove(unmarked, "Title", "Text"),
            "thread t2 is not marked as a lesson. The human marks lessons in the UI.");
        Assert.IsEmpty(LessonFiles());
    }

    [TestMethod]
    public void AuthorRepeatAndApprove_MissingLesson_IsInvalid_AndKeepsTheAgentProposal()
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Agent text");

        AssertInvalid(
            () => lessons.AuthorRepeatAndApprove(thread, "no-such-lesson"),
            "lesson 'no-such-lesson' not found. Run 'arv lesson list'.");
        var only = Proposals().Single();
        Assert.AreEqual(LessonProposalStatus.Pending, only.Status);
        Assert.AreEqual(Author.Agent, only.Author);
    }

    [TestMethod]
    public void AuthorAndApprove_BlankTitle_IsInvalid_AndWritesNothing()
    {
        Assert.ThrowsExactly<ReviewException>(() => lessons.AuthorAndApprove(thread, "   ", "Text"));
        Assert.IsEmpty(LessonFiles());
        Assert.IsEmpty(Proposals());
    }

    [TestMethod]
    public void AuthorAndApprove_OnClosedReview_IsConflict()
    {
        reviews.Close(review);

        var e = Assert.ThrowsExactly<ReviewException>(() => lessons.AuthorAndApprove(thread, "Title", "Text"));
        Assert.AreEqual(ReviewErrorKind.Conflict, e.Kind);
        Assert.IsEmpty(LessonFiles());
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
