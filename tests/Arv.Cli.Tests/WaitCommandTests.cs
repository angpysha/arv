using System.Diagnostics;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Core;
using Arv.Core.Reviews;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary><c>arv wait</c> (specs/005-agent-cli contracts/cli.md, FR-007…FR-014).</summary>
[TestClass]
public sealed class WaitCommandTests
{
    private const string Cr = "Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.";

    // ---- setup -----------------------------------------------------------------------------

    private static TempGitRepo FeatureRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\n");
        return repo;
    }

    private static ReviewId Submit(TempGitRepo repo, string summary)
    {
        using var s = new OpenedService(repo);
        return s.Service.Submit(summary, null).Review;
    }

    private static void Verdict(TempGitRepo repo, ReviewId id, Verdict verdict, string? note = null)
    {
        using var s = new OpenedService(repo);
        var round = s.Service.Get(id).Rounds[^1].Number;
        s.Service.SetVerdict(id, round, verdict, note);
    }

    private static void AddThread(TempGitRepo repo, ReviewId id, string body)
    {
        using var s = new OpenedService(repo);
        s.Service.CreateThread(new NewThread(id, 1, "a.txt", Side.New, 1, 1, ThreadType.Blocking, body, Author.Human));
    }

    /// <summary>In-process run with redirected stdout (TOON unless --format says otherwise).</summary>
    private static (int Code, string Out, string Err) Run(TempGitRepo repo, bool terminal, params string[] args)
    {
        var @out = new StringWriter();
        var err = new StringWriter();
        var code = Dispatcher.Run(
            args,
            CommandRegistry.All,
            new ConsoleIo(@out, err, repo.Root, _ => null, stdoutIsRedirected: !terminal));
        return (code, @out.ToString(), err.ToString());
    }

    private static (int Code, string Out, string Err) Run(TempGitRepo repo, params string[] args) => Run(repo, false, args);

    private static string ArvDir(TempGitRepo repo) => Path.Combine(repo.Root, ".arv");

    // ---- already decided: same as show -------------------------------------------------------

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Wait_VerdictAlreadyGiven_PrintsShow_AndExitsLikeShow(string format)
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        AddThread(repo, id, "Why, though?");
        Verdict(repo, id, Arv.Core.Reviews.Verdict.ChangesRequested, "See thread");

        var show = Run(repo, "--format", format, "show", "r_1");
        var sw = Stopwatch.StartNew();
        var wait = Run(repo, "--format", format, "wait", "r_1");

        Assert.AreEqual(2, wait.Code, wait.Err);
        Assert.AreEqual(show.Code, wait.Code);
        Assert.AreEqual(show.Out, wait.Out);
        Assert.AreEqual(string.Empty, wait.Err);
        Assert.IsTrue(sw.Elapsed < TimeSpan.FromSeconds(1), $"returned after {sw.Elapsed}");
    }

    [TestMethod]
    public void Wait_Approved_Exits0()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        Verdict(repo, id, Arv.Core.Reviews.Verdict.Approved);

        var wait = Run(repo, "wait", "r_1");

        Assert.AreEqual(0, wait.Code, wait.Err);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: approved\nsummary: first round\nthreads: []\nnext: Approved. Commit without changing files.\n",
            wait.Out);
    }

    [TestMethod]
    public void Wait_ClosedPendingReview_PrintsShow_AndExits0()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        using (var s = new OpenedService(repo))
        {
            s.Service.Close(id);
        }

        var show = Run(repo, "show", "r_1");
        var wait = Run(repo, "wait", "r_1");

        Assert.AreEqual(0, wait.Code, wait.Err);
        Assert.AreEqual(show.Out, wait.Out);
        StringAssert.EndsWith(wait.Out, "next: Review is closed. Run arv submit to start a new review.\n");
    }

    // ---- timeout -----------------------------------------------------------------------------

    [TestMethod]
    public void Wait_TimeoutZero_ChecksOnce_Exits3_WithTimeoutNext()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var sw = Stopwatch.StartNew();
        var wait = Run(repo, "wait", "--timeout", "0");

        Assert.AreEqual(3, wait.Code, wait.Err);
        Assert.IsTrue(sw.Elapsed < TimeSpan.FromSeconds(1), $"took {sw.Elapsed}");
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: pending\nsummary: first round\nthreads: []\nnext: No verdict yet. Run arv wait r_1 again.\n",
            wait.Out);
        Assert.AreEqual(string.Empty, wait.Err);
    }

    [TestMethod]
    public void Wait_TimeoutOne_Exits3_AfterAboutASecond()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var sw = Stopwatch.StartNew();
        var wait = Run(repo, "--format", "json", "wait", "r_1", "--timeout=1");

        Assert.AreEqual(3, wait.Code, wait.Err);
        Assert.IsTrue(sw.Elapsed >= TimeSpan.FromSeconds(1) && sw.Elapsed < TimeSpan.FromSeconds(2.5), $"took {sw.Elapsed}");
        using var doc = JsonDocument.Parse(wait.Out);
        Assert.AreEqual("pending", doc.RootElement.GetProperty("verdict").GetString());
        Assert.AreEqual("No verdict yet. Run arv wait r_1 again.", doc.RootElement.GetProperty("next").GetString());
    }

    // ---- waking up ---------------------------------------------------------------------------

    [TestMethod]
    [DataRow(Arv.Core.Reviews.Verdict.Approved, 0)]
    [DataRow(Arv.Core.Reviews.Verdict.ChangesRequested, 2)]
    public void Wait_WakesUpAfterVerdictFromAnotherConnection(Verdict verdict, int expectedCode)
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        var verdictAt = TimeSpan.Zero;
        var sw = Stopwatch.StartNew();
        var writer = Task.Run(() =>
        {
            Thread.Sleep(600);
            Verdict(repo, id, verdict);
            verdictAt = sw.Elapsed;
        });

        var wait = Run(repo, "wait", "r_1", "--timeout", "20");
        var doneAt = sw.Elapsed;
        writer.GetAwaiter().GetResult();

        Assert.AreEqual(expectedCode, wait.Code, wait.Err);
        Assert.IsTrue(doneAt - verdictAt < TimeSpan.FromSeconds(1), $"verdict at {verdictAt}, woke at {doneAt}");
        Assert.AreEqual(Run(repo, "show", "r_1").Out, wait.Out);
    }

    [TestMethod]
    public void Wait_NewRoundWhileWaiting_KeepsWaiting_ForTheNewRoundsVerdict()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        var writer = Task.Run(() =>
        {
            Thread.Sleep(400);
            repo.WriteFile("a.txt", "two\n");
            Submit(repo, "second round");
            Thread.Sleep(600);
            Verdict(repo, id, Arv.Core.Reviews.Verdict.Approved);
        });

        var wait = Run(repo, "wait", "r_1", "--timeout", "20");
        writer.GetAwaiter().GetResult();

        Assert.AreEqual(0, wait.Code, wait.Err);
        StringAssert.StartsWith(wait.Out, "review: r_1\nround: 2\nverdict: approved\nsummary: second round\n");
    }

    [TestMethod]
    public void Wait_DatabaseHeldByWriter_DoesNotFail_AndWakesAfterCommit()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        var writer = Task.Run(() =>
        {
            Thread.Sleep(300);
            using var s = new OpenedService(repo);
            using var connection = s.Store.OpenConnection();
            using (var begin = connection.CreateCommand())
            {
                begin.CommandText = "BEGIN IMMEDIATE";
                begin.ExecuteNonQuery();
            }

            using (var update = connection.CreateCommand())
            {
                update.CommandText = "UPDATE round SET verdict = 'changes_requested' WHERE review_id = 1";
                update.ExecuteNonQuery();
            }

            Thread.Sleep(1200); // hold the write lock across several polls
            using var commit = connection.CreateCommand();
            commit.CommandText = "COMMIT";
            commit.ExecuteNonQuery();
        });

        var wait = Run(repo, "wait", "r_1", "--timeout", "20");
        writer.GetAwaiter().GetResult();

        Assert.AreEqual(2, wait.Code, wait.Err);
        StringAssert.Contains(wait.Out, "verdict: changes_requested\n");
        Assert.AreEqual(string.Empty, wait.Err);
    }

    // ---- formats and stderr ------------------------------------------------------------------

    [TestMethod]
    public void Wait_InTerminal_PrintsHumanText_AndAWaitingLineOnStderr()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var wait = Run(repo, true, "wait", "r_1", "--timeout", "1");

        Assert.AreEqual(3, wait.Code, wait.Err);
        Assert.AreEqual("Waiting for a verdict on r_1 (up to 1 s)...\n", wait.Err);
        Assert.AreEqual(
            "r_1 round 1: pending\nSummary: first round\nOpen threads: none\nNext: No verdict yet. Run arv wait r_1 again.\n",
            wait.Out);
    }

    [TestMethod]
    public void Wait_InTerminal_TimeoutZero_PrintsNoWaitingLine()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var wait = Run(repo, true, "wait", "r_1", "--timeout", "0");

        Assert.AreEqual(3, wait.Code);
        Assert.AreEqual(string.Empty, wait.Err);
    }

    [TestMethod]
    public void Wait_ChangesRequestedWithThreads_UsesThreadsNext()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        AddThread(repo, id, "Why, though?");
        Verdict(repo, id, Arv.Core.Reviews.Verdict.ChangesRequested);

        var wait = Run(repo, "wait", "r_1");

        Assert.AreEqual(2, wait.Code);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: changes_requested\nsummary: first round\n"
            + "threads[1]{id,type,file,lines,status,body}:\n  t1,blocking,a.txt,1,open,\"Why, though?\"\n"
            + "next: \"" + Cr + "\"\n",
            wait.Out);
    }

    // ---- errors ------------------------------------------------------------------------------

    [TestMethod]
    [DataRow("-1")]
    [DataRow("abc")]
    [DataRow("86401")]
    [DataRow("1.5")]
    [DataRow(" 5")]
    [DataRow("+5")]
    [DataRow("")]
    [DataRow("9999999")]
    public void Wait_InvalidTimeout_Fails_WithoutCreatingStore(string value)
    {
        using var repo = FeatureRepo();

        var wait = Run(repo, "wait", "--timeout", value);

        Assert.AreEqual(1, wait.Code);
        Assert.AreEqual(string.Empty, wait.Out);
        Assert.AreEqual($"arv: invalid --timeout '{value}' (expected whole seconds from 0 to 86400).\n", wait.Err);
        Assert.IsFalse(Directory.Exists(ArvDir(repo)));
    }

    [TestMethod]
    [DataRow("0", 0)]
    [DataRow("86400", 86400)]
    [DataRow("007", 7)]
    public void ParseTimeout_AcceptsBounds(string value, int expected)
    {
        Assert.AreEqual(expected, WaitCommand.ParseTimeout(value));
        Assert.AreEqual(90, WaitCommand.ParseTimeout(null));
    }

    [TestMethod]
    public void Wait_TimeoutWithoutValue_Fails()
    {
        using var repo = FeatureRepo();

        var wait = Run(repo, "wait", "--timeout");

        Assert.AreEqual(1, wait.Code);
        Assert.AreEqual("arv: option '--timeout' requires a value.\n", wait.Err);
    }

    [TestMethod]
    public void Wait_ExtraArgument_Fails()
    {
        using var repo = FeatureRepo();

        var wait = Run(repo, "wait", "r_1", "r_2");

        Assert.AreEqual(1, wait.Code);
        Assert.AreEqual("arv: unexpected argument 'r_2' for 'wait'. Run 'arv wait --help'.\n", wait.Err);
        Assert.IsFalse(Directory.Exists(ArvDir(repo)));
    }

    [TestMethod]
    public void Wait_InvalidId_Fails_WithoutCreatingStore()
    {
        using var repo = FeatureRepo();

        var wait = Run(repo, "wait", "r12");

        Assert.AreEqual(1, wait.Code);
        Assert.AreEqual("arv: invalid review id 'r12' (expected r_<number>).\n", wait.Err);
        Assert.IsFalse(Directory.Exists(ArvDir(repo)));
    }

    [TestMethod]
    public void Wait_UnknownReview_Fails()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var wait = Run(repo, "wait", "r_99");

        Assert.AreEqual(1, wait.Code);
        Assert.AreEqual(string.Empty, wait.Out);
        Assert.AreEqual("arv: review r_99 not found.\n", wait.Err);
    }

    [TestMethod]
    public void Wait_NoReviewForBranch_Fails_LikeShow()
    {
        using var repo = FeatureRepo();

        var result = ArvRepoHelpers.RunArv(repo, "wait", "--timeout", "0");

        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(string.Empty, result.Stdout);
        Assert.AreEqual("arv: no review for branch 'feature'. Run arv submit -m <summary>.\n", ArvRepoHelpers.Lf(result.Stderr));
    }

    [TestMethod]
    public void Wait_Help_PrintsUsage()
    {
        using var repo = FeatureRepo();

        var wait = Run(repo, "wait", "--help");

        Assert.AreEqual(0, wait.Code);
        StringAssert.StartsWith(wait.Out, "Usage: arv wait [<review-id>] [--timeout <seconds>]\n");
        Assert.IsFalse(Directory.Exists(ArvDir(repo)));
    }

    [TestMethod]
    public void IsDecided_FollowsLatestRoundAndClosure()
    {
        var review = new Review(new ReviewId(1), "f", "main", ReviewKind.Code, null, ReviewStatus.Open, "2026-11-17T00:00:00.000Z");
        Round R(Verdict v) => new(new ReviewId(1), 1, "b", "h", "t", "s", v, null, "2026-11-17T00:00:00.000Z");

        Assert.IsFalse(Waiting.VerdictWaiter.IsDecided(new ReviewState(review, [R(Arv.Core.Reviews.Verdict.Pending)], [])));
        Assert.IsTrue(Waiting.VerdictWaiter.IsDecided(new ReviewState(review, [R(Arv.Core.Reviews.Verdict.Approved)], [])));
        Assert.IsTrue(Waiting.VerdictWaiter.IsDecided(
            new ReviewState(review with { Status = ReviewStatus.Closed }, [R(Arv.Core.Reviews.Verdict.Pending)], [])));
    }

    // ---- cancellation (010 T015) -----------------------------------------------------------

    private static (int Code, string Out, string Err) RunCancellable(TempGitRepo repo, CancellationToken token, params string[] args)
    {
        var commands = CommandRegistry.All.Select(c => c is WaitCommand ? new WaitCommand(token) : c).ToList();
        var @out = new StringWriter();
        var err = new StringWriter();
        var code = Dispatcher.Run(args, commands, new ConsoleIo(@out, err, repo.Root, _ => null, stdoutIsRedirected: true));
        return (code, @out.ToString(), err.ToString());
    }

    [TestMethod]
    public void Cancellation_EndsARunningWait_WithinOneSecond_WithoutOutput()
    {
        using var repo = FeatureRepo();
        Submit(repo, "s");
        using var cts = new CancellationTokenSource();

        var run = Task.Run(() => RunCancellable(repo, cts.Token, "wait", "--timeout", "30"));
        Thread.Sleep(500);
        Assert.IsFalse(run.IsCompleted, "the wait must still be running before the cancel");
        var stopwatch = Stopwatch.StartNew();
        cts.Cancel();

        Assert.IsTrue(run.Wait(TimeSpan.FromSeconds(5)), "the cancelled wait did not return");
        stopwatch.Stop();
        Assert.IsLessThanOrEqualTo(TimeSpan.FromSeconds(1), stopwatch.Elapsed, $"cancel took {stopwatch.Elapsed}");
        var (code, @out, _) = run.Result;
        Assert.AreEqual(1, code);
        Assert.AreEqual(string.Empty, @out);
    }

    [TestMethod]
    public void Cancellation_BeforeTheWait_ReturnsAtOnce()
    {
        using var repo = FeatureRepo();
        Submit(repo, "s");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var stopwatch = Stopwatch.StartNew();
        var (code, @out, _) = RunCancellable(repo, cts.Token, "wait", "--timeout", "30");

        Assert.AreEqual(1, code);
        Assert.AreEqual(string.Empty, @out);
        Assert.IsLessThan(TimeSpan.FromSeconds(1), stopwatch.Elapsed);
    }

    [TestMethod]
    public void Cancellation_TokenThatIsNeverCancelled_KeepsCliBehaviour()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "s");
        Verdict(repo, id, Arv.Core.Reviews.Verdict.Approved);
        using var cts = new CancellationTokenSource();

        Assert.AreEqual(Run(repo, "wait"), RunCancellable(repo, cts.Token, "wait"));
        Assert.AreEqual(Run(repo, "wait", "--timeout", "0"), RunCancellable(repo, cts.Token, "wait", "--timeout", "0"));
    }

    [TestMethod]
    public void VerdictWaiter_Cancelled_ThrowsOperationCanceled()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "s");
        using var s = new OpenedService(repo);
        var waiter = new Waiting.VerdictWaiter(s.Store, s.Service);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        var stopwatch = Stopwatch.StartNew();
        Assert.ThrowsExactly<OperationCanceledException>(() => waiter.Wait(id, s.Service.Get(id), TimeSpan.FromSeconds(30), cts.Token));
        Assert.IsLessThan(TimeSpan.FromSeconds(2), stopwatch.Elapsed);
    }
}
