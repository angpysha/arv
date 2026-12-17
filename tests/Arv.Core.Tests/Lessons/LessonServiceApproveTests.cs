using Arv.Core.Lessons;
using Arv.Core.Repo;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests.Lessons;

/// <summary>T016: <see cref="LessonService.Approve"/> and <see cref="LessonService.Reject"/> (US2, US3, FR-006…FR-013, R-ATOMIC-1).</summary>
[TestClass]
public sealed class LessonServiceApproveTests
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

    private ThreadId MarkedThread(int start, int end)
    {
        var id = reviews.CreateThread(
            new NewThread(review, 1, "src/a.txt", Side.New, start, end, ThreadType.Blocking, "compare ordinally", Author.Human)).Thread.Id;
        reviews.SetLesson(id, true);
        return id;
    }

    private string LessonText(string id) => File.ReadAllText(Path.Combine(directory.Path, id + ".md"));

    private string[] LessonFiles() =>
        Directory.Exists(directory.Path)
            ? Directory.GetFiles(directory.Path).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray()
            : [];

    private string Occurrence(ThreadId t, string lines) =>
        $"- 2026-11-26 {store.StoreKey}/{review.Format()}/{t.Format()} feature src/a.txt:{lines}";

    private static void AssertInvalid(Action action, string message)
    {
        var e = Assert.ThrowsExactly<ReviewException>(action);
        Assert.AreEqual(ReviewErrorKind.Invalid, e.Kind);
        Assert.AreEqual(message, e.Message);
    }

    // ---- US2: new lessons ------------------------------------------------------------------

    [TestMethod]
    public void Approve_New_WritesLessonFile_AndLinksTheProposal() // US2-1
    {
        lessons.Propose(thread, Author.Agent, "Compare strings ordinally", "Pass StringComparison.Ordinal.\r\nAlways.");

        var p = lessons.Approve(thread);

        Assert.AreEqual(LessonProposalStatus.Approved, p.Status);
        Assert.AreEqual("compare-strings-ordinally", p.Lesson);
        Assert.AreEqual("Compare strings ordinally", p.ApprovedTitle);
        Assert.AreEqual("Pass StringComparison.Ordinal.\nAlways.", p.ApprovedBody);
        Assert.AreEqual("2026-11-26T09:30:00.000Z", p.DecidedAt);
        CollectionAssert.AreEqual(new[] { "compare-strings-ordinally.md" }, LessonFiles());
        Assert.AreEqual(
            "---\ntitle: Compare strings ordinally\ncount: 1\ncreated: 2026-11-26\nupdated: 2026-11-26\n---\n\n"
            + "Pass StringComparison.Ordinal.\nAlways.\n\n## Occurrences\n\n" + Occurrence(thread, "3-5") + "\n",
            LessonText("compare-strings-ordinally"));
    }

    [TestMethod]
    public void Approve_WithHumanEdit_WritesTheEdit_AndKeepsBothVersions() // US2-2
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Agent text");

        var p = lessons.Approve(thread, "  Compare strings ordinally ", "Human text");

        Assert.AreEqual("compare-strings-ordinally", p.Lesson);
        Assert.AreEqual("Strings", p.Title);
        Assert.AreEqual("Agent text", p.Body);
        Assert.AreEqual("Compare strings ordinally", p.ApprovedTitle);
        Assert.AreEqual("Human text", p.ApprovedBody);
        StringAssert.Contains(LessonText("compare-strings-ordinally"), "\n\nHuman text\n\n");
    }

    [TestMethod]
    public void Approve_OnlyTitleOrOnlyBody_IsInvalid_AndChangesNothing()
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Agent text");

        AssertInvalid(() => lessons.Approve(thread, "Title", null), "give both the title and the text of the lesson, or neither.");
        AssertInvalid(() => lessons.Approve(thread, null, "Body"), "give both the title and the text of the lesson, or neither.");
        Assert.IsEmpty(LessonFiles());
        Assert.AreEqual(LessonProposalStatus.Pending, lessons.Current(review)[thread].Status);
    }

    [TestMethod]
    public void Approve_SecondLessonWithSameId_GetsSuffix_AndFirstFileIsUntouched() // US2-5
    {
        lessons.Propose(thread, Author.Agent, "Compare strings ordinally", "First");
        lessons.Approve(thread);
        var first = File.ReadAllBytes(Path.Combine(directory.Path, "compare-strings-ordinally.md"));
        var other = MarkedThread(7, 7);
        lessons.Propose(other, Author.Agent, "COMPARE strings ordinally", "Second");

        var p = lessons.Approve(other);

        Assert.AreEqual("compare-strings-ordinally-2", p.Lesson);
        CollectionAssert.AreEqual(first, File.ReadAllBytes(Path.Combine(directory.Path, "compare-strings-ordinally.md")));
        StringAssert.Contains(LessonText("compare-strings-ordinally-2"), Occurrence(other, "7") + "\n");
    }

    [TestMethod]
    public void ProposeAgain_AfterApproval_IsInvalid() // US2-4
    {
        lessons.Propose(thread, Author.Agent, "Compare strings ordinally", "Text");
        lessons.Approve(thread);

        AssertInvalid(
            () => lessons.Propose(thread, Author.Agent, "Other", "Text"),
            $"the lesson of thread {thread.Format()} is already approved as compare-strings-ordinally.");
    }

    [TestMethod]
    public void Reject_KeepsNoFile_AndTheThreadAsksAgainWithTheNote() // US2-3
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Too generic text");

        var p = lessons.Reject(thread, "Too generic");

        Assert.AreEqual(LessonProposalStatus.Rejected, p.Status);
        Assert.AreEqual("Too generic", p.Note);
        Assert.IsEmpty(LessonFiles());
        var request = lessons.Requests(review).Single();
        Assert.AreEqual(thread, request.Thread.Thread.Id);
        Assert.AreEqual("Too generic", request.Note);
    }

    [TestMethod]
    public void Reject_EmptyNote_IsInvalid()
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Text");

        AssertInvalid(() => lessons.Reject(thread, "   "), Arv.Core.Lessons.LessonText.NoteError);
        Assert.AreEqual(LessonProposalStatus.Pending, lessons.Current(review)[thread].Status);
    }

    [TestMethod]
    public void Decisions_WithoutPendingProposal_AreInvalid()
    {
        var message = $"thread {thread.Format()} has no lesson proposal waiting for a decision.";
        AssertInvalid(() => lessons.Approve(thread), message);
        AssertInvalid(() => lessons.Reject(thread, "note"), message);
    }

    [TestMethod]
    public void Decisions_OnUnmarkedThread_AreInvalid()
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Text");
        reviews.SetLesson(thread, false); // withdraws the pending proposal

        AssertInvalid(() => lessons.Approve(thread), $"thread {thread.Format()} is not marked as a lesson.");
    }

    [TestMethod]
    public void Decisions_OnClosedReview_AreConflict_AndUnknownThreadIsNotFound()
    {
        lessons.Propose(thread, Author.Agent, "Strings", "Text");
        reviews.Close(review);

        Assert.AreEqual(ReviewErrorKind.Conflict, Assert.ThrowsExactly<ReviewException>(() => lessons.Approve(thread)).Kind);
        Assert.AreEqual(ReviewErrorKind.Conflict, Assert.ThrowsExactly<ReviewException>(() => lessons.Reject(thread, "n")).Kind);
        Assert.AreEqual(ReviewErrorKind.NotFound, Assert.ThrowsExactly<ReviewException>(() => lessons.Approve(new ThreadId(99))).Kind);
        Assert.IsEmpty(LessonFiles());
    }

    // ---- US3: repeats ----------------------------------------------------------------------

    private string ApprovedLesson()
    {
        lessons.Propose(thread, Author.Agent, "Compare strings ordinally", "Pass Ordinal.");
        return lessons.Approve(thread).Lesson!;
    }

    [TestMethod]
    public void Approve_Repeat_RaisesCount_AndAppendsOccurrence() // US3-1
    {
        var lesson = ApprovedLesson();
        var repeat = MarkedThread(8, 9);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);

        var p = lessons.Approve(repeat);

        Assert.AreEqual(lesson, p.Lesson);
        Assert.IsNull(p.ApprovedTitle);
        CollectionAssert.AreEqual(new[] { "compare-strings-ordinally.md" }, LessonFiles());
        Assert.AreEqual(
            "---\ntitle: Compare strings ordinally\ncount: 2\ncreated: 2026-11-26\nupdated: 2026-11-26\n---\n\nPass Ordinal.\n\n"
            + "## Occurrences\n\n" + Occurrence(thread, "3-5") + "\n" + Occurrence(repeat, "8-9") + "\n",
            LessonText(lesson));
    }

    [TestMethod]
    public void Approve_Repeat_KeepsHumanEditsAndUnknownKeys()
    {
        var lesson = ApprovedLesson();
        var path = Path.Combine(directory.Path, lesson + ".md");
        File.WriteAllText(
            path,
            "---\ntitle: Edited by hand\ncount: 5\ncreated: 2026-01-01\nupdated: 2026-01-02\nowner: andrii\n---\n\n"
            + "Hand-written body.\n\n## Occurrences\n\n- not a parsable line\n");
        var repeat = MarkedThread(8, 8);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);

        lessons.Approve(repeat);

        Assert.AreEqual(
            "---\ntitle: Edited by hand\ncount: 6\ncreated: 2026-01-01\nupdated: 2026-11-26\nowner: andrii\n---\n\n"
            + "Hand-written body.\n\n## Occurrences\n\n- not a parsable line\n" + Occurrence(repeat, "8") + "\n",
            File.ReadAllText(path));
    }

    [TestMethod]
    public void Approve_Repeat_WithEdit_IsInvalid()
    {
        var lesson = ApprovedLesson();
        var repeat = MarkedThread(8, 8);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);

        AssertInvalid(
            () => lessons.Approve(repeat, "New title", "New body"),
            "a repeat of an existing lesson cannot be edited; approve or reject it.");
        StringAssert.Contains(LessonText(lesson), "count: 1\n");
    }

    [TestMethod]
    public void Reject_Repeat_KeepsTheCount() // US3-3
    {
        var lesson = ApprovedLesson();
        var repeat = MarkedThread(8, 8);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);

        lessons.Reject(repeat, "This is a different lesson");

        StringAssert.Contains(LessonText(lesson), "count: 1\n");
        Assert.AreEqual("This is a different lesson", lessons.Requests(review).Single().Note);
    }

    [TestMethod]
    public void Approve_Repeat_OfDeletedLesson_IsInvalid_AndStaysPending() // US3-4
    {
        var lesson = ApprovedLesson();
        var repeat = MarkedThread(8, 8);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);
        File.Delete(Path.Combine(directory.Path, lesson + ".md"));

        AssertInvalid(() => lessons.Approve(repeat), $"lesson '{lesson}' not found. Run 'arv lesson list'.");
        Assert.AreEqual(LessonProposalStatus.Pending, lessons.Current(review)[repeat].Status);
    }

    [TestMethod]
    public void Approve_Repeat_OfDamagedLesson_IsInvalid()
    {
        var lesson = ApprovedLesson();
        var repeat = MarkedThread(8, 8);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);
        File.WriteAllText(Path.Combine(directory.Path, lesson + ".md"), "no front matter\n");

        var e = Assert.ThrowsExactly<ReviewException>(() => lessons.Approve(repeat));

        Assert.AreEqual(ReviewErrorKind.Invalid, e.Kind);
        StringAssert.StartsWith(e.Message, $"lesson file .arv/lessons/{lesson}.md cannot be read: ");
    }

    [TestMethod]
    public void Approve_TwoRepeatsInOneReview_RaiseCountByTwo() // US3-5
    {
        var lesson = ApprovedLesson();
        var first = MarkedThread(6, 6);
        var second = MarkedThread(7, 7);
        lessons.ProposeRepeat(first, Author.Agent, lesson);
        lessons.ProposeRepeat(second, Author.Agent, lesson);

        lessons.Approve(first);
        lessons.Approve(second);

        StringAssert.Contains(LessonText(lesson), "count: 3\n");
    }

    // ---- R-ATOMIC-1: idempotency and failures ----------------------------------------------

    /// <summary>The state an approval leaves when the file was written but the commit did not happen.</summary>
    private void Unapprove(ThreadId t)
    {
        using var db = Sql.OpenRaw(store.DatabasePath);
        Sql.Exec(
            db,
            "UPDATE lesson_proposal SET status = 'pending', lesson = NULL, approved_title = NULL, approved_body = NULL, "
            + $"decided_at = NULL WHERE thread_id = {t.Value} AND status = 'approved'");
    }

    [TestMethod]
    public void Approve_Repeat_AfterUncommittedApproval_DoesNotCountTwice()
    {
        var lesson = ApprovedLesson();
        var repeat = MarkedThread(8, 8);
        lessons.ProposeRepeat(repeat, Author.Agent, lesson);
        lessons.Approve(repeat);
        var written = LessonText(lesson);
        Unapprove(repeat);

        var p = lessons.Approve(repeat);

        Assert.AreEqual(LessonProposalStatus.Approved, p.Status);
        Assert.AreEqual(written, LessonText(lesson));
        StringAssert.Contains(written, "count: 2\n");
    }

    [TestMethod]
    public void Approve_New_AfterUncommittedApproval_ReusesTheWrittenFile()
    {
        var lesson = ApprovedLesson();
        Unapprove(thread);

        var p = lessons.Approve(thread);

        Assert.AreEqual(lesson, p.Lesson);
        CollectionAssert.AreEqual(new[] { lesson + ".md" }, LessonFiles());
    }

    [TestMethod]
    public void Approve_WhenTheFileCannotBeWritten_StaysPending_WithoutTemporaryFiles()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Read-only directories do not block file creation on Windows.");
            return;
        }

        lessons.Propose(thread, Author.Agent, "Compare strings ordinally", "Text");
        Directory.CreateDirectory(directory.Path);
        File.SetUnixFileMode(directory.Path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => lessons.Approve(thread));
        }
        finally
        {
            File.SetUnixFileMode(directory.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.AreEqual(LessonProposalStatus.Pending, lessons.Current(review)[thread].Status);
        Assert.IsEmpty(LessonFiles());
    }

    // ---- the user's work is untouched (SC-006, FR-023) ----------------------------------------

    [TestMethod]
    public void Approve_ChangesOnlyArv_AndNotTheSnapshotTree()
    {
        lessons.Propose(thread, Author.Agent, "Compare strings ordinally", "Text");
        var before = repo.Snapshot(excludeArvRefs: true);
        var treeBefore = reviews.Submit("same", null);

        lessons.Approve(thread);

        Assert.AreEqual(before, repo.Snapshot(excludeArvRefs: true));
        var treeAfter = reviews.Submit("same", null);
        Assert.AreEqual(treeBefore.Round, treeAfter.Round, "an approved lesson must not change the snapshot tree");
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
