using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Output;
using Arv.Cli.Tests.TestSupport;
using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>T013/T014: <c>arv reply</c> (005 contracts/cli.md "arv reply", data-model.md "Стан для reply").</summary>
[TestClass]
public sealed class ReplyCommandTests
{
    private const string RemainingNext = "Reply to the remaining open threads, then run arv submit -m <summary>.";
    private const string DoneNext = "Run arv submit -m <summary> to submit the fixes.";

    private static TempGitRepo FeatureRepo() => ReplyTestSupport.FeatureRepo();

    private static ProcessResult Arv(TempGitRepo repo, params string[] args) => ReplyTestSupport.Arv(repo, args);

    /// <summary>A submitted review r_1 with threads t1, t2, t3 (all open).</summary>
    private static TempGitRepo RepoWithThreads(params string[] statuses)
    {
        var repo = FeatureRepo();
        var id = ReplyTestSupport.Submit(repo, "s");
        for (var i = 0; i < statuses.Length; i++)
        {
            ReplyTestSupport.Thread(repo, id.Value, i + 1, statuses[i]);
        }

        return repo;
    }

    /// <summary>In-process dispatcher with a terminal stdout, so the human text is chosen.</summary>
    private static (int Code, string Out, string Err) RunInTerminal(string workingDirectory, params string[] args)
    {
        var @out = new StringWriter();
        var err = new StringWriter();
        var code = Dispatcher.Run(args, CommandRegistry.All, new ConsoleIo(@out, err, workingDirectory, _ => null, stdoutIsRedirected: false));
        return (code, @out.ToString(), err.ToString());
    }

    private static string Lf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static void AssertError(ProcessResult result, string expectedStderr)
    {
        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        Assert.AreEqual(expectedStderr + "\n", Lf(result.Stderr));
        Assert.AreEqual(string.Empty, result.Stdout);
    }

    private static string ThreadStatusOf(TempGitRepo repo, long thread) =>
        ReplyTestSupport.Query(repo, "SELECT status FROM thread WHERE id = $p0", thread).Single();

    // ---- TOON ------------------------------------------------------------------------------

    [TestMethod]
    public void Reply_Toon_Fixed_ResolvesThread_AndCountsRemainingOpen()
    {
        using var repo = RepoWithThreads("open", "open", "open");

        var result = Arv(repo, "reply", "t3", "-m", "Added the null check", "--fixed");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(string.Empty, result.Stderr);
        Assert.AreEqual(
            "thread: t3\nreview: r_1\nstatus: resolved\nopen: 2\nnext: \"" + RemainingNext + "\"\n",
            result.Stdout);
        Assert.AreEqual("resolved", ThreadStatusOf(repo, 3));
    }

    [TestMethod]
    public void Reply_Toon_WithoutFixed_KeepsThreadOpen()
    {
        using var repo = RepoWithThreads("open", "open");

        var result = Arv(repo, "reply", "t2", "-m", "Why not keep it?");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "thread: t2\nreview: r_1\nstatus: open\nopen: 2\nnext: \"" + RemainingNext + "\"\n",
            result.Stdout);
        Assert.AreEqual("open", ThreadStatusOf(repo, 2));
    }

    [TestMethod]
    public void Reply_Toon_FixedLastOpenThread_NextIsSubmit()
    {
        using var repo = RepoWithThreads("resolved", "open");

        var result = Arv(repo, "--format", "toon", "reply", "t2", "--message", "done", "--fixed");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "thread: t2\nreview: r_1\nstatus: resolved\nopen: 0\nnext: " + DoneNext + "\n",
            result.Stdout);
    }

    [TestMethod]
    public void Reply_WithoutFixed_OnResolvedThread_DoesNotReopenIt()
    {
        using var repo = RepoWithThreads("resolved");

        var result = Arv(repo, "reply", "t1", "--message=Thanks");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual("thread: t1\nreview: r_1\nstatus: resolved\nopen: 0\nnext: " + DoneNext + "\n", result.Stdout);
        Assert.AreEqual("resolved", ThreadStatusOf(repo, 1));
    }

    [TestMethod]
    public void Reply_FixedOnResolvedThread_StaysResolved()
    {
        using var repo = RepoWithThreads("resolved", "open");

        var result = Arv(repo, "reply", "t1", "-m", "again", "--fixed");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual("thread: t1\nreview: r_1\nstatus: resolved\nopen: 1\nnext: \"" + RemainingNext + "\"\n", result.Stdout);
    }

    // ---- JSON ------------------------------------------------------------------------------

    [TestMethod]
    public void Reply_Json_Fixed_ExactText()
    {
        using var repo = RepoWithThreads("open", "open", "open");

        var result = Arv(repo, "--format", "json", "reply", "t3", "-m", "Added the null check", "--fixed");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "{\"thread\":\"t3\",\"review\":\"r_1\",\"status\":\"resolved\",\"open\":2,\"next\":\"" + RemainingNext + "\"}\n",
            result.Stdout);

        using var doc = JsonDocument.Parse(result.Stdout);
        CollectionAssert.AreEqual(
            new[] { "thread", "review", "status", "open", "next" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual(JsonValueKind.Number, doc.RootElement.GetProperty("open").ValueKind);
    }

    [TestMethod]
    public void Reply_Json_WithoutFixed_LastThread_ExactText()
    {
        using var repo = RepoWithThreads("resolved", "open");

        var result = Arv(repo, "--format", "json", "reply", "t2", "-m", "Question back");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "{\"thread\":\"t2\",\"review\":\"r_1\",\"status\":\"open\",\"open\":1,\"next\":\"" + RemainingNext + "\"}\n",
            result.Stdout);
    }

    [TestMethod]
    public void Reply_Json_FixedLastThread_NextIsSubmit()
    {
        using var repo = RepoWithThreads("open");

        var result = Arv(repo, "--format", "json", "reply", "t1", "-m", "done", "--fixed");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "{\"thread\":\"t1\",\"review\":\"r_1\",\"status\":\"resolved\",\"open\":0,\"next\":\"" + DoneNext + "\"}\n",
            result.Stdout);
    }

    // ---- human text ------------------------------------------------------------------------

    [TestMethod]
    public void Reply_Human_Fixed_OneOpenThreadLeft()
    {
        using var repo = RepoWithThreads("open", "open");

        var (code, @out, err) = RunInTerminal(repo.Root, "reply", "t2", "-m", "fixed", "--fixed");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(string.Empty, err);
        Assert.AreEqual("Replied in t2 of r_1; thread resolved. 1 open thread left.\nNext: " + RemainingNext + "\n", @out);
    }

    [TestMethod]
    public void Reply_Human_WithoutFixed_TwoOpenThreadsLeft()
    {
        using var repo = RepoWithThreads("open", "open");

        var (code, @out, err) = RunInTerminal(repo.Root, "reply", "t1", "-m", "a question");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual("Replied in t1 of r_1. 2 open threads left.\nNext: " + RemainingNext + "\n", @out);
    }

    [TestMethod]
    public void Reply_Human_Fixed_NoOpenThreadsLeft()
    {
        using var repo = RepoWithThreads("open");

        var (code, @out, err) = RunInTerminal(repo.Root, "reply", "t1", "-m", "done", "--fixed");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual("Replied in t1 of r_1; thread resolved. No open threads left.\nNext: " + DoneNext + "\n", @out);
    }

    [TestMethod]
    public void ReplyOutput_Human_MatchesContractExample()
    {
        var result = new ReplyResult(new ReviewId(12), ThreadStatus.Resolved, new Comment(1, new ThreadId(3), 2, Author.Agent, "x", "2026-01-02T03:04:05.678Z"));
        var open = new ReplyResult(new ReviewId(12), ThreadStatus.Open, new Comment(1, new ThreadId(3), 2, Author.Agent, "x", "2026-01-02T03:04:05.678Z"));

        Assert.AreEqual(
            "Replied in t3 of r_12; thread resolved. 1 open thread left.\nNext: " + RemainingNext + "\n",
            ReplyOutput.Human(result, 1, fixedRequested: true));
        Assert.AreEqual(
            "Replied in t3 of r_12. 2 open threads left.\nNext: " + RemainingNext + "\n",
            ReplyOutput.Human(open, 2, fixedRequested: false));
        Assert.AreEqual(
            "thread: t3\nreview: r_12\nstatus: resolved\nopen: 1\nnext: \"" + RemainingNext + "\"\n",
            ReplyOutput.Toon(result, 1));
        Assert.AreEqual(
            "{\"thread\":\"t3\",\"review\":\"r_12\",\"status\":\"resolved\",\"open\":1,\"next\":\"" + RemainingNext + "\"}\n",
            ReplyOutput.Json(result, 1));
    }

    // ---- stored comment --------------------------------------------------------------------

    [TestMethod]
    public void Reply_StoresTextByteForByte_AsAgent_OnLatestRound()
    {
        using var repo = FeatureRepo();
        var id = ReplyTestSupport.Submit(repo, "round 1");
        ReplyTestSupport.Thread(repo, id.Value, 1, "open");
        repo.WriteFile("a.txt", "two\n");
        ReplyTestSupport.Submit(repo, "round 2");
        const string text = "  First line, with \"quotes\", commas\nsecond: line\ttab\nпривіт  \n";

        var result = Arv(repo, "reply", "t1", "-m", text);

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        var rows = ReplyTestSupport.Query(
            repo,
            "SELECT c.author, r.number, c.body FROM comment c JOIN round r ON r.id = c.round_id "
            + "WHERE c.thread_id = 1 ORDER BY c.id");
        Assert.HasCount(2, rows);
        Assert.AreEqual("agent|2|" + text, rows[1]);
    }

    [TestMethod]
    public void Show_AfterReplyFixed_NoLongerListsThread()
    {
        using var repo = RepoWithThreads("open", "open");
        ReplyTestSupport.Exec(repo, "UPDATE round SET verdict = 'changes_requested' WHERE review_id = 1");

        Assert.AreEqual(0, Arv(repo, "reply", "t1", "-m", "done", "--fixed").ExitCode);
        var show = Arv(repo, "show");

        Assert.AreEqual(2, show.ExitCode, show.Stderr);
        StringAssert.Contains(show.Stdout, "threads[1]{id,type,file,lines,status,body}:\n  t2,");
        Assert.IsFalse(show.Stdout.Contains("  t1,", StringComparison.Ordinal), show.Stdout);
    }

    // ---- errors ----------------------------------------------------------------------------

    public static IEnumerable<object[]> ArgumentErrors =>
    [
        [new[] { "reply" }, "arv: missing thread id. Run 'arv reply --help'."],
        [new[] { "reply", "-m", "text" }, "arv: missing thread id. Run 'arv reply --help'."],
        [new[] { "reply", "3", "-m", "text" }, "arv: invalid thread id '3' (expected t<number>)."],
        [new[] { "reply", "t_3", "-m", "text" }, "arv: invalid thread id 't_3' (expected t<number>)."],
        [new[] { "reply", "r_3", "-m", "text" }, "arv: invalid thread id 'r_3' (expected t<number>)."],
        [new[] { "reply", "t0", "-m", "text" }, "arv: invalid thread id 't0' (expected t<number>)."],
        [new[] { "reply", "t1" }, "arv: option '--message' is required."],
        [new[] { "reply", "t1", "--fixed" }, "arv: option '--message' is required."],
        [new[] { "reply", "t1", "-m", "a", "--message", "b" }, "arv: option '--message' specified more than once."],
        [new[] { "reply", "t1", "-m", "a", "--message=b" }, "arv: option '--message' specified more than once."],
        [new[] { "reply", "t1", "-m", "" }, "arv: reply text must not be empty."],
        [new[] { "reply", "t1", "--message=  \n\t " }, "arv: reply text must not be empty."],
        [new[] { "reply", "t1", "t2", "-m", "text" }, "arv: unexpected argument 't2' for 'reply'. Run 'arv reply --help'."],
        [new[] { "reply", "t1", "-m", "text", "--force" }, "arv: unknown option '--force' for 'reply'. Run 'arv reply --help'."],
    ];

    [TestMethod]
    [DynamicData(nameof(ArgumentErrors))]
    public void Reply_ArgumentError_Fails_WithoutCreatingStore(string[] args, string expected)
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, args), expected);
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    [DynamicData(nameof(ArgumentErrors))]
    public void Reply_ArgumentError_LeavesDatabaseUnchanged(string[] args, string expected)
    {
        using var repo = RepoWithThreads("open", "open");
        var before = ReplyTestSupport.DbState(repo);

        AssertError(Arv(repo, args), expected);
        CollectionAssert.AreEqual(before, ReplyTestSupport.DbState(repo));
    }

    [TestMethod]
    public void Reply_UnknownThread_FailsWithCoreNotFound_DatabaseUnchanged()
    {
        using var repo = RepoWithThreads("open");
        var before = ReplyTestSupport.DbState(repo);

        AssertError(Arv(repo, "reply", "t9", "-m", "text", "--fixed"), "arv: thread t9 not found.");
        CollectionAssert.AreEqual(before, ReplyTestSupport.DbState(repo));
    }

    [TestMethod]
    public void Reply_ClosedReview_FailsWithCoreConflict_DatabaseUnchanged()
    {
        using var repo = RepoWithThreads("open");
        ReplyTestSupport.Exec(repo, "UPDATE review SET status = 'closed' WHERE id = 1");
        var before = ReplyTestSupport.DbState(repo);

        AssertError(Arv(repo, "reply", "t1", "-m", "text", "--fixed"), "arv: review r_1 is closed; it cannot be changed.");
        CollectionAssert.AreEqual(before, ReplyTestSupport.DbState(repo));
    }

    [TestMethod]
    public void Help_ListsReply_AndReplyHelpPrintsUsage_WithoutCreatingStore()
    {
        using var repo = FeatureRepo();

        var help = Arv(repo, "--help");
        var usage = Arv(repo, "reply", "--help");

        Assert.AreEqual(0, help.ExitCode);
        StringAssert.Contains(help.Stdout, "  reply");
        Assert.AreEqual(0, usage.ExitCode, usage.Stderr);
        StringAssert.StartsWith(usage.Stdout, "Usage: arv reply <thread-id> -m <text> [--fixed]\n");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }
}
