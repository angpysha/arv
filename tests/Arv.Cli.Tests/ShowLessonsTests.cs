using System.Text.Json;
using Arv.Cli.Output;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>T014: the <c>lessons</c> field and <c>next</c> of <c>arv show</c> / <c>arv wait</c> (specs/007-lessons/contracts/cli.md "Зміни show і wait").</summary>
[TestClass]
public sealed class ShowLessonsTests
{
    private const string Body = "Compare strings ordinally, not with the current culture.";
    private const string ApprovedWithLessons =
        "Approved. Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then commit without changing files.";
    private const string PendingWithLessons =
        "Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then run arv wait r_1.";
    private const string LessonRow = "  t3,src/Auth/TokenService.cs,41-48,\"\",\"" + Body + "\"\n";

    private static (int Code, string Out, string Err) Run(TempGitRepo repo, params string[] args) =>
        LessonTestSupport.Run(repo.Root, false, args);

    private static (int Code, string Out, string Err) RunInTerminal(TempGitRepo repo, params string[] args) =>
        LessonTestSupport.Run(repo.Root, true, args);

    /// <summary>The contract example: r_1 "Handle token refresh" with a resolved marked thread t3 at 41-48.</summary>
    private static TempGitRepo ContractRepo()
    {
        var repo = LessonTestSupport.SubmittedRepo("Handle token refresh");
        LessonTestSupport.Thread(repo, 3, lesson: true, status: "resolved", file: "src/Auth/TokenService.cs", start: 41, end: 48, body: Body);
        return repo;
    }

    private static ReviewState State(TempGitRepo repo)
    {
        using var s = new OpenedService(repo);
        return s.Service.Get(new ReviewId(1));
    }

    // ---- show: TOON / JSON / human ---------------------------------------------------------

    [TestMethod]
    public void Show_Toon_Approved_MatchesContractExample()
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "approved");

        var result = Run(repo, "show");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Err);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: approved\nsummary: Handle token refresh\nthreads: []\n"
            + "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow
            + "next: \"" + ApprovedWithLessons + "\"\n",
            result.Out);
    }

    [TestMethod]
    public void Show_Toon_Pending_LessonsByThreadId_OneLineIsBareNumber_RejectedNote()
    {
        using var repo = ContractRepo();
        LessonTestSupport.Thread(repo, 1, lesson: true, status: "open", file: "a.txt", start: 1, end: 1, body: "Keep it simple", type: "nit");
        LessonTestSupport.RejectedProposal(repo, 3, "Too specific");

        var result = Run(repo, "--format", "toon", "show", "r_1");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: pending\nsummary: Handle token refresh\n"
            + "threads[1]{id,type,file,lines,status,body}:\n  t1,nit,a.txt,1,open,Keep it simple\n"
            + "lessons[2]{thread,file,lines,note,body}:\n"
            + "  t1,a.txt,1,\"\",Keep it simple\n"
            + "  t3,src/Auth/TokenService.cs,41-48,Too specific,\"" + Body + "\"\n"
            + "next: \"" + PendingWithLessons + "\"\n",
            result.Out);
    }

    [TestMethod]
    public void Show_Json_Approved_LessonsAfterThreads_NoteNullOrString()
    {
        using var repo = ContractRepo();
        LessonTestSupport.Thread(repo, 4, lesson: true, status: "resolved", file: "a.txt", start: 1, end: 1, body: "b4");
        LessonTestSupport.RejectedProposal(repo, 4, "Say why");
        LessonTestSupport.SetVerdict(repo, "approved");

        var result = Run(repo, "--format", "json", "show");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "{\"review\":\"r_1\",\"round\":1,\"verdict\":\"approved\",\"summary\":\"Handle token refresh\",\"threads\":[],"
            + "\"lessons\":["
            + "{\"thread\":\"t3\",\"file\":\"src/Auth/TokenService.cs\",\"lines\":\"41-48\",\"note\":null,\"body\":\"" + Body + "\"},"
            + "{\"thread\":\"t4\",\"file\":\"a.txt\",\"lines\":\"1\",\"note\":\"Say why\",\"body\":\"b4\"}],"
            + "\"next\":\"" + ApprovedWithLessons + "\"}\n",
            result.Out);
        using var doc = JsonDocument.Parse(result.Out);
        CollectionAssert.AreEqual(
            new[] { "review", "round", "verdict", "summary", "threads", "lessons", "next" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual(JsonValueKind.String, doc.RootElement.GetProperty("lessons")[1].GetProperty("lines").ValueKind);
    }

    [TestMethod]
    public void Show_Human_ListsLessonsAfterThreads_FirstLines_AndRejectedNote()
    {
        using var repo = LessonTestSupport.SubmittedRepo("first round");
        LessonTestSupport.Thread(repo, 2, lesson: false, status: "open", body: "Open one");
        LessonTestSupport.Thread(repo, 3, lesson: true, status: "resolved", file: "src/Auth/TokenService.cs", start: 41, end: 48, body: "Compare ordinally\nsecond line");
        LessonTestSupport.Thread(repo, 5, lesson: true, status: "resolved", file: "a.txt", start: 1, end: 1, body: "Other");
        LessonTestSupport.RejectedProposal(repo, 5, "Too vague\r\nmore");

        var result = RunInTerminal(repo, "show", "r_1");

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(
            "r_1 round 1: pending\nSummary: first round\n"
            + "Open threads (1):\n  t2 blocking a.txt:1  Open one\n"
            + "Lessons to propose (2):\n"
            + "  t3 src/Auth/TokenService.cs:41-48  Compare ordinally\n"
            + "  t5 a.txt:1  Other\n"
            + "      rejected: Too vague\n"
            + "Next: " + PendingWithLessons + "\n",
            result.Out);
    }

    // ---- next: changes_requested unchanged, lessons still listed ---------------------------

    [TestMethod]
    public void Show_ChangesRequested_WithOpenThreads_NextUnchanged_LessonsListed()
    {
        using var repo = ContractRepo();
        LessonTestSupport.Thread(repo, 1, lesson: false, status: "open", body: "Fix");
        LessonTestSupport.SetVerdict(repo, "changes_requested");

        var result = Run(repo, "show");

        Assert.AreEqual(2, result.Code, result.Err);
        StringAssert.Contains(result.Out, "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow);
        StringAssert.EndsWith(
            result.Out,
            "next: \"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"\n");
    }

    [TestMethod]
    public void Show_ChangesRequested_WithNote_NextUnchanged_LessonsListed()
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "changes_requested", "See the note");

        var result = Run(repo, "show");

        Assert.AreEqual(2, result.Code, result.Err);
        StringAssert.Contains(result.Out, "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow);
        StringAssert.EndsWith(result.Out, "next: \"Address the verdict note, then run arv submit -m <summary>.\"\n");
    }

    [TestMethod]
    public void Show_ChangesRequested_Bare_NextUnchanged_LessonsListed()
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "changes_requested");

        var result = Run(repo, "show");

        Assert.AreEqual(2, result.Code, result.Err);
        StringAssert.Contains(result.Out, "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow);
        StringAssert.EndsWith(result.Out, "next: \"Make the requested changes, then run arv submit -m <summary>.\"\n");
    }

    // ---- no lessons: byte for byte as in 005 -----------------------------------------------

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    [DataRow("human")]
    public void Show_NoMarkedThreads_IdenticalTo005(string format)
    {
        using var repo = LessonTestSupport.SubmittedRepo("first round");
        LessonTestSupport.Thread(repo, 1, lesson: false, status: "open", body: "Fix");

        var result = RunShow(repo, format);

        AssertSameAs005(repo, format, result);
    }

    [TestMethod]
    [DataRow("pending")]
    [DataRow("approved")]
    public void Show_MarkedThreadWithPendingOrApprovedProposal_IsNotListed_OutputAs005(string proposal)
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "approved");
        if (string.Equals(proposal, "pending", StringComparison.Ordinal))
        {
            LessonTestSupport.PendingProposal(repo, 3);
        }
        else
        {
            LessonTestSupport.ApprovedProposal(repo, 3, "compare-strings-ordinally");
        }

        foreach (var format in new[] { "toon", "json", "human" })
        {
            var result = RunShow(repo, format);
            AssertSameAs005(repo, format, result);
            Assert.IsFalse(result.Out.Contains("lessons", StringComparison.Ordinal), format);
            Assert.IsFalse(result.Out.Contains("Lessons", StringComparison.Ordinal), format);
        }

        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: approved\nsummary: Handle token refresh\nthreads: []\nnext: Approved. Commit without changing files.\n",
            Run(repo, "show").Out);
    }

    [TestMethod]
    public void Show_WithdrawnProposal_ThreadListedAgain()
    {
        using var repo = ContractRepo();
        Assert.AreEqual(0, Run(repo, "lesson", "propose", "t3", "--title", "T", "-m", "B").Code);
        StringAssert.EndsWith(Run(repo, "show").Out, "next: Run arv wait r_1 to block until the human verdict.\n");

        ReplyTestSupport.Exec(repo, "UPDATE lesson_proposal SET status = 'withdrawn', decided_at = '2026-01-02T03:04:05.678Z'");

        StringAssert.Contains(Run(repo, "show").Out, "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow);
    }

    [TestMethod]
    public void Show_ClosedReview_NoLessons_OutputAs005()
    {
        using var repo = ContractRepo();
        LessonTestSupport.Close(repo);

        foreach (var format in new[] { "toon", "json", "human" })
        {
            AssertSameAs005(repo, format, RunShow(repo, format));
        }

        StringAssert.EndsWith(Run(repo, "show").Out, "next: Review is closed. Run arv submit to start a new review.\n");
    }

    // ---- wait ------------------------------------------------------------------------------

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    [DataRow("human")]
    public void Wait_Approved_WithLessons_SameAsShow(string format)
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "approved");

        var show = RunShow(repo, format);
        var wait = RunCommand(repo, format, "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(0, wait.Code, wait.Err);
        Assert.AreEqual(string.Empty, wait.Err);
        Assert.AreEqual(show.Out, wait.Out);
        StringAssert.Contains(wait.Out, ApprovedWithLessons);
    }

    [TestMethod]
    public void Wait_Toon_Approved_ExactText()
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "approved");

        var wait = Run(repo, "wait");

        Assert.AreEqual(0, wait.Code, wait.Err);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: approved\nsummary: Handle token refresh\nthreads: []\n"
            + "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow
            + "next: \"" + ApprovedWithLessons + "\"\n",
            wait.Out);
    }

    [TestMethod]
    public void Wait_ChangesRequested_WithLessons_NextUnchanged_Exit2()
    {
        using var repo = ContractRepo();
        LessonTestSupport.SetVerdict(repo, "changes_requested");

        var wait = Run(repo, "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(2, wait.Code, wait.Err);
        StringAssert.Contains(wait.Out, "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow);
        StringAssert.EndsWith(wait.Out, "next: \"Make the requested changes, then run arv submit -m <summary>.\"\n");
    }

    [TestMethod]
    public void Wait_Timeout_WithLessons_Toon_ListsLessons_NextUnchanged()
    {
        using var repo = ContractRepo();

        var wait = Run(repo, "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(ExitCodes.Timeout, wait.Code, wait.Err);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: pending\nsummary: Handle token refresh\nthreads: []\n"
            + "lessons[1]{thread,file,lines,note,body}:\n" + LessonRow
            + "next: No verdict yet. Run arv wait r_1 again.\n",
            wait.Out);
    }

    [TestMethod]
    public void Wait_Timeout_WithLessons_Json()
    {
        using var repo = ContractRepo();

        var wait = Run(repo, "--format", "json", "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(ExitCodes.Timeout, wait.Code, wait.Err);
        Assert.AreEqual(
            "{\"review\":\"r_1\",\"round\":1,\"verdict\":\"pending\",\"summary\":\"Handle token refresh\",\"threads\":[],"
            + "\"lessons\":[{\"thread\":\"t3\",\"file\":\"src/Auth/TokenService.cs\",\"lines\":\"41-48\",\"note\":null,\"body\":\"" + Body + "\"}],"
            + "\"next\":\"No verdict yet. Run arv wait r_1 again.\"}\n",
            wait.Out);
    }

    [TestMethod]
    public void Wait_Timeout_WithLessons_Human()
    {
        using var repo = ContractRepo();
        LessonTestSupport.RejectedProposal(repo, 3, "Too specific\nmore");

        var wait = RunInTerminal(repo, "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(ExitCodes.Timeout, wait.Code, wait.Err);
        Assert.AreEqual(
            "r_1 round 1: pending\nSummary: Handle token refresh\nOpen threads: none\n"
            + "Lessons to propose (1):\n"
            + "  t3 src/Auth/TokenService.cs:41-48  " + Body + "\n"
            + "      rejected: Too specific\n"
            + "Next: No verdict yet. Run arv wait r_1 again.\n",
            wait.Out);
    }

    [TestMethod]
    public void Wait_NoMarkedThreads_Timeout_IdenticalTo005()
    {
        using var repo = LessonTestSupport.SubmittedRepo("first round");

        var wait = Run(repo, "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(ExitCodes.Timeout, wait.Code, wait.Err);
        Assert.AreEqual(ShowOutput.Toon(State(repo), "No verdict yet. Run arv wait r_1 again."), wait.Out);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: pending\nsummary: first round\nthreads: []\nnext: No verdict yet. Run arv wait r_1 again.\n",
            wait.Out);
    }

    // ---- helpers ---------------------------------------------------------------------------

    private static (int Code, string Out, string Err) RunShow(TempGitRepo repo, string format) =>
        RunCommand(repo, format, "show", "r_1");

    private static (int Code, string Out, string Err) RunCommand(TempGitRepo repo, string format, params string[] args) =>
        string.Equals(format, "human", StringComparison.Ordinal)
            ? RunInTerminal(repo, args)
            : Run(repo, ["--format", format, .. args]);

    /// <summary>The output equals the 005 rendering of the same state without lessons.</summary>
    private static void AssertSameAs005(TempGitRepo repo, string format, (int Code, string Out, string Err) result)
    {
        Assert.AreEqual(string.Empty, result.Err, format);
        var state = State(repo);
        var expected = format switch
        {
            "toon" => ShowOutput.Toon(state),
            "json" => ShowOutput.Json(state),
            _ => ShowOutput.Human(state),
        };
        Assert.AreEqual(expected, result.Out, format);
        Assert.AreEqual(ShowOutput.ExitCode(state), result.Code, format);
    }
}
