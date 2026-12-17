using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Lessons;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>Shared setup for the 007 lesson tests (specs/007-lessons/contracts/cli.md).</summary>
internal static class LessonTestSupport
{
    private const string Ts = "2026-01-02T03:04:05.678Z";

    /// <summary>A repo on <c>feature</c> with one changed file and a submitted review r_1 (store created).</summary>
    public static TempGitRepo SubmittedRepo(string summary = "s")
    {
        var repo = ReplyTestSupport.FeatureRepo();
        ReplyTestSupport.Submit(repo, summary);
        return repo;
    }

    /// <summary>Inserts a thread on round 1 of review 1 with its first (human) comment.</summary>
    public static void Thread(
        TempGitRepo repo,
        long id,
        bool lesson,
        string status = "resolved",
        string file = "a.txt",
        int start = 1,
        int end = 1,
        string body = "Fix this",
        string type = "blocking")
    {
        ReplyTestSupport.Exec(
            repo,
            "INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, status, is_lesson) "
            + "VALUES ($p0, 1, (SELECT id FROM round WHERE review_id = 1 AND number = 1), $p1, 'new', $p2, $p3, $p4, $p5, $p6)",
            id, file, start, end, type, status, lesson ? 1 : 0);
        ReplyTestSupport.Exec(
            repo,
            "INSERT INTO comment (thread_id, round_id, author, body, created_at) "
            + "VALUES ($p0, (SELECT id FROM round WHERE review_id = 1 AND number = 1), 'human', $p1, $p2)",
            id, body, Ts);
    }

    /// <summary>Sets the verdict of the latest round of review 1 (SQL, so open blocking threads do not matter).</summary>
    public static void SetVerdict(TempGitRepo repo, string verdict, string? note = null)
    {
        ReplyTestSupport.Exec(
            repo,
            "UPDATE round SET verdict = $p0 WHERE review_id = 1 AND number = (SELECT max(number) FROM round WHERE review_id = 1)",
            verdict);
        if (note is not null)
        {
            ReplyTestSupport.Exec(repo, "UPDATE round SET verdict_note = $p0 WHERE review_id = 1", note);
        }
    }

    public static void Close(TempGitRepo repo) =>
        ReplyTestSupport.Exec(repo, "UPDATE review SET status = 'closed' WHERE id = 1");

    /// <summary>An approved <c>new</c> proposal of <paramref name="thread"/> as lesson <paramref name="lesson"/>.</summary>
    public static void ApprovedProposal(TempGitRepo repo, long thread, string lesson) =>
        ReplyTestSupport.Exec(
            repo,
            "INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, repeats, status, note, "
            + "approved_title, approved_body, lesson, decided_at, created_at) "
            + "VALUES ($p0, (SELECT id FROM round WHERE review_id = 1 AND number = 1), 'agent', 'new', 'T', 'B', NULL, "
            + "'approved', NULL, 'T', 'B', $p1, $p2, $p2)",
            thread, lesson, Ts);

    /// <summary>A rejected <c>new</c> proposal of <paramref name="thread"/> with <paramref name="note"/>.</summary>
    public static void RejectedProposal(TempGitRepo repo, long thread, string note) =>
        ReplyTestSupport.Exec(
            repo,
            "INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, repeats, status, note, "
            + "approved_title, approved_body, lesson, decided_at, created_at) "
            + "VALUES ($p0, (SELECT id FROM round WHERE review_id = 1 AND number = 1), 'agent', 'new', 'T', 'B', NULL, "
            + "'rejected', $p1, NULL, NULL, NULL, $p2, $p2)",
            thread, note, Ts);

    /// <summary>A pending <c>new</c> proposal of <paramref name="thread"/>.</summary>
    public static void PendingProposal(TempGitRepo repo, long thread) =>
        ReplyTestSupport.Exec(
            repo,
            "INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, repeats, status, note, "
            + "approved_title, approved_body, lesson, decided_at, created_at) "
            + "VALUES ($p0, (SELECT id FROM round WHERE review_id = 1 AND number = 1), 'agent', 'new', 'T', 'B', NULL, "
            + "'pending', NULL, NULL, NULL, NULL, NULL, $p1)",
            thread, Ts);

    /// <summary>Every lesson proposal row, by id.</summary>
    public static string[] Proposals(TempGitRepo repo) =>
        ReplyTestSupport.Query(
            repo,
            "SELECT id, thread_id, round_id, author, kind, title, body, repeats, status, note, lesson, decided_at "
            + "FROM lesson_proposal ORDER BY id");

    /// <summary>Writes a valid lesson file <c>.arv/lessons/&lt;id&gt;.md</c>.</summary>
    public static void WriteLesson(TempGitRepo repo, string id, string title)
    {
        var occurrence = new LessonOccurrence(
            "2026-11-25", "3f9a0c1b2d4e", new ReviewId(1), new ThreadId(1), "feature", "src/a.cs", 3, 5);
        var model = LessonFile.CreateNew(title, "Body of " + title, occurrence);
        new LessonDirectory(repo.Root).WriteAtomic(id, LessonFile.Render(model));
    }

    /// <summary>In-process run; <paramref name="terminal"/> picks the human text, otherwise TOON unless <c>--format</c> says otherwise.</summary>
    public static (int Code, string Out, string Err) Run(string workingDirectory, bool terminal, params string[] args)
    {
        var @out = new StringWriter();
        var err = new StringWriter();
        var code = Dispatcher.Run(
            args,
            CommandRegistry.All,
            new ConsoleIo(@out, err, workingDirectory, _ => null, stdoutIsRedirected: !terminal));
        return (code, @out.ToString(), err.ToString());
    }

    public static string Lf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal);
}

/// <summary>T014: <c>arv lesson propose</c> (specs/007-lessons/contracts/cli.md "arv lesson propose").</summary>
[TestClass]
public sealed class LessonCommandTests
{
    // The 005 TOON encoder quotes a string only when TOON requires it (e.g. a ','), so these print bare.
    private const string RemainingNext =
        "Propose the remaining lessons with arv lesson propose <thread> --title <title> -m <text>.";

    private const string DoneNext = "The human approves lessons in the UI. Continue with the review.";

    private static (int Code, string Out, string Err) Run(TempGitRepo repo, params string[] args) =>
        LessonTestSupport.Run(repo.Root, false, args);

    private static (int Code, string Out, string Err) RunInTerminal(TempGitRepo repo, params string[] args) =>
        LessonTestSupport.Run(repo.Root, true, args);

    private static void AssertError((int Code, string Out, string Err) result, string expectedStderr)
    {
        Assert.AreEqual(1, result.Code, result.Err);
        Assert.AreEqual(expectedStderr + "\n", LessonTestSupport.Lf(result.Err));
        Assert.AreEqual(string.Empty, result.Out);
    }

    /// <summary>Review r_1 with marked threads t1, t2 and an unmarked thread t3.</summary>
    private static TempGitRepo RepoWithMarkedThreads()
    {
        var repo = LessonTestSupport.SubmittedRepo();
        LessonTestSupport.Thread(repo, 1, lesson: true);
        LessonTestSupport.Thread(repo, 2, lesson: true);
        LessonTestSupport.Thread(repo, 3, lesson: false);
        return repo;
    }

    private static string ArvDir(TempGitRepo repo) => Path.Combine(repo.Root, ".arv");

    // ---- argument errors (no .arv/) --------------------------------------------------------

    private static readonly string LongTitle = new('x', 121);
    private static readonly string LongBody = new('x', 4001);

    public static IEnumerable<object[]> ArgumentErrors =>
    [
        [new[] { "lesson" }, "arv: missing subcommand. Run 'arv lesson --help'."],
        [new[] { "lesson", "frobnicate" }, "arv: unknown subcommand 'frobnicate' for 'lesson'. Run 'arv lesson --help'."],
        [new[] { "lesson", "propose" }, "arv: missing thread id. Run 'arv lesson propose --help'."],
        [new[] { "lesson", "propose", "--title", "T", "-m", "B" }, "arv: missing thread id. Run 'arv lesson propose --help'."],
        [new[] { "lesson", "propose", "3", "--title", "T", "-m", "B" }, "arv: invalid thread id '3' (expected t<number>)."],
        [new[] { "lesson", "propose", "t0", "--title", "T", "-m", "B" }, "arv: invalid thread id 't0' (expected t<number>)."],
        [new[] { "lesson", "propose", "r_1", "--repeats", "x" }, "arv: invalid thread id 'r_1' (expected t<number>)."],
        [new[] { "lesson", "propose", "t1", "t2", "--title", "T", "-m", "B" }, "arv: unexpected argument 't2' for 'lesson propose'. Run 'arv lesson propose --help'."],
        [new[] { "lesson", "propose", "t1" }, "arv: give --title and -m for a new lesson, or --repeats <lesson-id>."],
        [new[] { "lesson", "propose", "t1", "--repeats", "x", "--title", "T" }, "arv: --repeats cannot be combined with --title or -m."],
        [new[] { "lesson", "propose", "t1", "--repeats", "x", "-m", "B" }, "arv: --repeats cannot be combined with --title or -m."],
        [new[] { "lesson", "propose", "t1", "--repeats", "x", "--message", "B" }, "arv: --repeats cannot be combined with --title or -m."],
        [new[] { "lesson", "propose", "t1", "--title", "T" }, "arv: a new lesson needs both --title and -m."],
        [new[] { "lesson", "propose", "t1", "-m", "B" }, "arv: a new lesson needs both --title and -m."],
        [new[] { "lesson", "propose", "t1", "--message", "B" }, "arv: a new lesson needs both --title and -m."],
        [new[] { "lesson", "propose", "t1", "--title", "T", "-m", "a", "--message", "b" }, "arv: option '--message' specified more than once."],
        [new[] { "lesson", "propose", "t1", "--title", "", "-m", "B" }, "arv: lesson title must be one line of 1 to 120 characters."],
        [new[] { "lesson", "propose", "t1", "--title", "   ", "-m", "B" }, "arv: lesson title must be one line of 1 to 120 characters."],
        [new[] { "lesson", "propose", "t1", "--title", "a\nb", "-m", "B" }, "arv: lesson title must be one line of 1 to 120 characters."],
        [new[] { "lesson", "propose", "t1", "--title", LongTitle, "-m", "B" }, "arv: lesson title must be one line of 1 to 120 characters."],
        [new[] { "lesson", "propose", "t1", "--title", "T", "-m", "" }, "arv: lesson text must have 1 to 4000 characters."],
        [new[] { "lesson", "propose", "t1", "--title", "T", "-m", " \n\t " }, "arv: lesson text must have 1 to 4000 characters."],
        [new[] { "lesson", "propose", "t1", "--title", "T", "-m", LongBody }, "arv: lesson text must have 1 to 4000 characters."],
        [new[] { "lesson", "propose", "t1", "--repeats", "Bad_Id" }, "arv: invalid lesson id 'Bad_Id' (expected lowercase letters, digits and '-')."],
        [new[] { "lesson", "propose", "t1", "--repeats", "-x" }, "arv: invalid lesson id '-x' (expected lowercase letters, digits and '-')."],
    ];

    [TestMethod]
    [DynamicData(nameof(ArgumentErrors))]
    public void Propose_ArgumentError_PrintsContractText_AndDoesNotCreateStore(string[] args, string expected)
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        AssertError(Run(repo, args), expected);
        Assert.IsFalse(Directory.Exists(ArvDir(repo)), ".arv/ must not be created on argument errors");
    }

    [TestMethod]
    public void Propose_ArgumentError_DoesNotChangeExistingStore()
    {
        using var repo = RepoWithMarkedThreads();
        var before = LessonTestSupport.Proposals(repo);

        AssertError(Run(repo, "lesson", "propose", "t1", "--title", "T"), "arv: a new lesson needs both --title and -m.");

        CollectionAssert.AreEqual(before, LessonTestSupport.Proposals(repo));
    }

    [TestMethod]
    public void Propose_TitleOf120CharactersAfterTrim_AndBodyOf4000_AreAccepted()
    {
        using var repo = RepoWithMarkedThreads();

        var result = Run(repo, "lesson", "propose", "t1", "--title", "  " + new string('x', 120) + "  ", "-m", new string('y', 4000));

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(new string('x', 120), ReplyTestSupport.Query(repo, "SELECT title FROM lesson_proposal").Single());
    }

    // ---- help ------------------------------------------------------------------------------

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    public void LessonHelp_PrintsUsage_Exit0_NoStore(string flag)
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        var result = Run(repo, "lesson", flag);

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Err);
        StringAssert.StartsWith(result.Out, "Usage: arv lesson <subcommand>\n");
        StringAssert.Contains(result.Out, "propose");
        Assert.IsFalse(Directory.Exists(ArvDir(repo)));
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    public void ProposeHelp_PrintsUsage_Exit0_NoStore(string flag)
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        var result = Run(repo, "lesson", "propose", flag);

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Err);
        StringAssert.StartsWith(
            result.Out,
            "Usage: arv lesson propose <thread-id> --title <title> -m <text>\n"
            + "       arv lesson propose <thread-id> --repeats <lesson-id>\n");
        Assert.IsFalse(Directory.Exists(ArvDir(repo)));
    }

    // ---- success: new ----------------------------------------------------------------------

    [TestMethod]
    public void Propose_New_Toon_WaitingOne_RemainingNext()
    {
        using var repo = RepoWithMarkedThreads();

        var result = Run(repo, "lesson", "propose", "t1", "--title", "Compare strings ordinally", "-m", "Use StringComparison.Ordinal.");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Err);
        Assert.AreEqual(
            "thread: t1\nreview: r_1\nkind: new\nstatus: pending\nwaiting: 1\nnext: " + RemainingNext + "\n",
            result.Out);
        CollectionAssert.AreEqual(
            new[] { "1|1|1|agent|new|Compare strings ordinally|Use StringComparison.Ordinal.|null|pending|null|null|null" },
            LessonTestSupport.Proposals(repo));
    }

    [TestMethod]
    public void Propose_New_Toon_LastWaitingThread_DoneNext()
    {
        using var repo = RepoWithMarkedThreads();
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t1", "--title", "A", "-m", "a").Code);

        var result = Run(repo, "--format", "toon", "lesson", "propose", "t2", "--title", "B", "--message", "b");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "thread: t2\nreview: r_1\nkind: new\nstatus: pending\nwaiting: 0\nnext: " + DoneNext + "\n",
            result.Out);
    }

    [TestMethod]
    public void Propose_New_Json_ExactText_AndNoRepeatsKey()
    {
        using var repo = RepoWithMarkedThreads();

        var result = Run(repo, "--format", "json", "lesson", "propose", "t2", "--title", "T", "-m", "line one\nline two");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "{\"thread\":\"t2\",\"review\":\"r_1\",\"kind\":\"new\",\"status\":\"pending\",\"waiting\":1,\"next\":\"" + RemainingNext + "\"}\n",
            result.Out);
        using var doc = JsonDocument.Parse(result.Out);
        CollectionAssert.AreEqual(
            new[] { "thread", "review", "kind", "status", "waiting", "next" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual(JsonValueKind.Number, doc.RootElement.GetProperty("waiting").ValueKind);
        Assert.AreEqual("line one\nline two", ReplyTestSupport.Query(repo, "SELECT body FROM lesson_proposal").Single());
    }

    [TestMethod]
    public void Propose_New_Human_WaitingOne()
    {
        using var repo = RepoWithMarkedThreads();

        var result = RunInTerminal(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "Proposed a lesson for t1 of r_1; waiting for the human. 1 marked thread still needs a proposal.\n"
            + "Next: " + RemainingNext + "\n",
            result.Out);
    }

    [TestMethod]
    public void Propose_New_Human_WaitingZero()
    {
        using var repo = RepoWithMarkedThreads();
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t2", "--title", "T", "-m", "B").Code);

        var result = RunInTerminal(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "Proposed a lesson for t1 of r_1; waiting for the human. No marked threads need a proposal.\n"
            + "Next: " + DoneNext + "\n",
            result.Out);
    }

    [TestMethod]
    public void Propose_Human_ManyWaiting_UsesPlural()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.Thread(repo, 4, lesson: true);

        var result = RunInTerminal(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B");

        Assert.AreEqual(0, result.Code, result.Err);
        StringAssert.StartsWith(
            result.Out,
            "Proposed a lesson for t1 of r_1; waiting for the human. 2 marked threads still need a proposal.\n");
    }

    // ---- success: repeat -------------------------------------------------------------------

    [TestMethod]
    public void Propose_Repeat_Toon_HasRepeatsAfterKind()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.WriteLesson(repo, "compare-strings-ordinally", "Compare strings ordinally");

        var result = Run(repo, "lesson", "propose", "t1", "--repeats", "compare-strings-ordinally");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "thread: t1\nreview: r_1\nkind: repeat\nrepeats: compare-strings-ordinally\nstatus: pending\nwaiting: 1\nnext: "
            + RemainingNext + "\n",
            result.Out);
        CollectionAssert.AreEqual(
            new[] { "1|1|1|agent|repeat|null|null|compare-strings-ordinally|pending|null|null|null" },
            LessonTestSupport.Proposals(repo));
    }

    [TestMethod]
    public void Propose_Repeat_Json_MatchesContractExample()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.WriteLesson(repo, "compare-strings-ordinally", "Compare strings ordinally");
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B").Code);

        var result = Run(repo, "--format", "json", "lesson", "propose", "t2", "--repeats", "compare-strings-ordinally");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "{\"thread\":\"t2\",\"review\":\"r_1\",\"kind\":\"repeat\",\"repeats\":\"compare-strings-ordinally\","
            + "\"status\":\"pending\",\"waiting\":0,\"next\":\"" + DoneNext + "\"}\n",
            result.Out);
    }

    [TestMethod]
    public void Propose_Repeat_Human()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.WriteLesson(repo, "compare-strings-ordinally", "Compare strings ordinally");

        var result = RunInTerminal(repo, "lesson", "propose", "t1", "--repeats", "compare-strings-ordinally");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "Proposed t1 of r_1 as a repeat of compare-strings-ordinally; waiting for the human. "
            + "1 marked thread still needs a proposal.\n"
            + "Next: " + RemainingNext + "\n",
            result.Out);
    }

    // ---- supersede -------------------------------------------------------------------------

    [TestMethod]
    public void Propose_Again_SupersedesPending_AndStillCountsTheThreadAsProposed()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.WriteLesson(repo, "compare-strings-ordinally", "Compare strings ordinally");
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t1", "--title", "First", "-m", "first").Code);

        var result = Run(repo, "lesson", "propose", "t1", "--repeats", "compare-strings-ordinally");

        Assert.AreEqual(0, result.Code, result.Err);
        StringAssert.Contains(result.Out, "waiting: 1\n");
        var rows = ReplyTestSupport.Query(
            repo, "SELECT id, kind, status, decided_at IS NOT NULL FROM lesson_proposal ORDER BY id");
        CollectionAssert.AreEqual(new[] { "1|new|superseded|1", "2|repeat|pending|0" }, rows);
    }

    // ---- core errors -----------------------------------------------------------------------

    [TestMethod]
    public void Propose_UnknownThread_NotFound()
    {
        using var repo = RepoWithMarkedThreads();

        AssertError(Run(repo, "lesson", "propose", "t9", "--title", "T", "-m", "B"), "arv: thread t9 not found.");
        Assert.AreEqual(0, LessonTestSupport.Proposals(repo).Length);
    }

    [TestMethod]
    public void Propose_ClosedReview_CoreConflictText_DatabaseUnchanged()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.Close(repo);

        AssertError(
            Run(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B"),
            "arv: review r_1 is closed; it cannot be changed.");
        Assert.AreEqual(0, LessonTestSupport.Proposals(repo).Length);
    }

    [TestMethod]
    public void Propose_UnmarkedThread_Fails()
    {
        using var repo = RepoWithMarkedThreads();

        AssertError(
            Run(repo, "lesson", "propose", "t3", "--title", "T", "-m", "B"),
            "arv: thread t3 is not marked as a lesson. The human marks lessons in the UI.");
        Assert.AreEqual(0, LessonTestSupport.Proposals(repo).Length);
    }

    [TestMethod]
    public void Propose_ThreadMarkedThenUnmarkedViaService_Fails()
    {
        using var repo = RepoWithMarkedThreads();
        using (var s = new OpenedService(repo))
        {
            s.Service.SetLesson(new ThreadId(2), false);
        }

        AssertError(
            Run(repo, "lesson", "propose", "t2", "--title", "T", "-m", "B"),
            "arv: thread t2 is not marked as a lesson. The human marks lessons in the UI.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Propose_AlreadyApproved_Fails_DatabaseUnchanged(bool repeat)
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.WriteLesson(repo, "compare-strings-ordinally", "Compare strings ordinally");
        LessonTestSupport.ApprovedProposal(repo, 1, "compare-strings-ordinally");
        var before = LessonTestSupport.Proposals(repo);

        var result = repeat
            ? Run(repo, "lesson", "propose", "t1", "--repeats", "compare-strings-ordinally")
            : Run(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B");

        AssertError(result, "arv: the lesson of thread t1 is already approved as compare-strings-ordinally.");
        CollectionAssert.AreEqual(before, LessonTestSupport.Proposals(repo));
    }

    [TestMethod]
    public void Propose_RepeatOfMissingLesson_WithoutLessonsDirectory_Fails()
    {
        using var repo = RepoWithMarkedThreads();
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv", "lessons")));

        AssertError(
            Run(repo, "lesson", "propose", "t1", "--repeats", "no-such-lesson"),
            "arv: lesson 'no-such-lesson' not found. Run 'arv lesson list'.");
        Assert.AreEqual(0, LessonTestSupport.Proposals(repo).Length);
    }

    [TestMethod]
    public void Propose_RepeatOfMissingLesson_KeepsEarlierPendingProposal()
    {
        using var repo = RepoWithMarkedThreads();
        LessonTestSupport.WriteLesson(repo, "other", "Other");
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B").Code);
        var before = LessonTestSupport.Proposals(repo);

        AssertError(
            Run(repo, "lesson", "propose", "t1", "--repeats", "no-such-lesson"),
            "arv: lesson 'no-such-lesson' not found. Run 'arv lesson list'.");

        CollectionAssert.AreEqual(before, LessonTestSupport.Proposals(repo));
        Assert.AreEqual("pending", ReplyTestSupport.Query(repo, "SELECT status FROM lesson_proposal").Single());
    }

    [TestMethod]
    public void Propose_RepeatOfBrokenLesson_Fails_WithReason_DatabaseUnchanged()
    {
        using var repo = RepoWithMarkedThreads();
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t1", "--title", "T", "-m", "B").Code);
        var lessons = Path.Combine(repo.Root, ".arv", "lessons");
        Directory.CreateDirectory(lessons);
        File.WriteAllText(Path.Combine(lessons, "broken.md"), "not a lesson file\n");
        Assert.IsFalse(new LessonDirectory(repo.Root).TryRead("broken", out _, out var reason));
        Assert.IsFalse(reason.EndsWith('.'), "the reason is followed by the contract's own '.'");
        var before = LessonTestSupport.Proposals(repo);

        AssertError(
            Run(repo, "lesson", "propose", "t1", "--repeats", "broken"),
            "arv: lesson file .arv/lessons/broken.md cannot be read: " + reason + ".");

        CollectionAssert.AreEqual(before, LessonTestSupport.Proposals(repo));
    }
}
