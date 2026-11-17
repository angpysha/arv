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

/// <summary>US3: <c>arv show</c> (contracts/cli.md "arv show", FR-035…FR-037, docs/plan.md §4.3).</summary>
[TestClass]
public sealed class ShowCommandTests
{
    private const string Ts = "2026-01-02T03:04:05.678Z";
    private const string PendingNext = "next: Run arv wait r_1 to block until the human verdict.\n";

    // ---- setup -----------------------------------------------------------------------------

    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>, with one changed file.</summary>
    private static TempGitRepo FeatureRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\n");
        return repo;
    }

    /// <summary>Submits the work tree in-process (same store the apphost opens later).</summary>
    private static ReviewId Submit(TempGitRepo repo, string summary)
    {
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        using var store = ArvStore.Open(info);
        return new ReviewService(info, store, git).Submit(summary, null).Review;
    }

    /// <summary>Runs SQL with positional parameters <c>$p0</c>, <c>$p1</c>, … (thread operations arrive with US4).</summary>
    private static void Exec(TempGitRepo repo, string sql, params object[] parameters)
    {
        var git = new Git(environment: repo.GitEnvironment);
        using var store = ArvStore.Open(RepoLocator.Locate(repo.Root, git));
        using var connection = store.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.AddWithValue("$p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), parameters[i]);
        }

        command.ExecuteNonQuery();
    }

    private static void SetVerdict(TempGitRepo repo, long review, string verdict) =>
        Exec(repo, "UPDATE round SET verdict = $p0 WHERE review_id = $p1 AND number = (SELECT max(number) FROM round WHERE review_id = $p1)", verdict, review);

    private static void SetStatus(TempGitRepo repo, long review, string status) =>
        Exec(repo, "UPDATE review SET status = $p0 WHERE id = $p1", status, review);

    /// <summary>Inserts a thread on round 1 of <paramref name="review"/> with its first comment.</summary>
    private static void Thread(TempGitRepo repo, long review, long id, string type, string file, int start, int end, string status, string body)
    {
        Exec(
            repo,
            "INSERT INTO thread (id, review_id, round_id, file, side, line_start, line_end, type, status) "
            + "VALUES ($p0, $p1, (SELECT id FROM round WHERE review_id = $p1 AND number = 1), $p2, 'new', $p3, $p4, $p5, $p6)",
            id, review, file, start, end, type, status);
        Exec(
            repo,
            "INSERT INTO comment (thread_id, round_id, author, body, created_at) "
            + "VALUES ($p0, (SELECT id FROM round WHERE review_id = $p1 AND number = 1), 'human', $p2, $p3)",
            id, review, body, Ts);
    }

    private static ProcessResult Arv(TempGitRepo repo, params string[] args) =>
        ArvProcess.RunExecutable(
            ArvProcess.ApphostPath,
            repo.Root,
            args,
            repo.GitEnvironment.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal),
            ArvProcess.DefaultTimeout);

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

    // ---- TOON ------------------------------------------------------------------------------

    [TestMethod]
    public void Show_Toon_ListsOnlyOpenThreads_ById_AndExits2ForChangesRequested()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "Handle token refresh");
        Thread(repo, id.Value, 5, "nit", "src/Api/Program.cs", 12, 12, "open", "Rename var");
        Thread(repo, id.Value, 4, "question", "src/x.cs", 1, 2, "resolved", "Closed one");
        Thread(repo, id.Value, 3, "blocking", "src/Auth/TokenService.cs", 41, 48, "open", "Null check missing, see line 41");
        SetVerdict(repo, id.Value, "changes_requested");

        var result = Arv(repo, "show");

        Assert.AreEqual(2, result.ExitCode, result.Stderr);
        Assert.AreEqual(string.Empty, result.Stderr);
        Assert.AreEqual(
            "review: r_1\n"
            + "round: 1\n"
            + "verdict: changes_requested\n"
            + "summary: Handle token refresh\n"
            + "threads[2]{id,type,file,lines,status,body}:\n"
            + "  t3,blocking,src/Auth/TokenService.cs,41-48,open,\"Null check missing, see line 41\"\n"
            + "  t5,nit,src/Api/Program.cs,12,open,Rename var\n"
            + "next: \"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"\n",
            result.Stdout);
    }

    [TestMethod]
    public void Show_Toon_NoOpenThreads_PrintsEmptyList()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        Thread(repo, id.Value, 1, "nit", "a.txt", 1, 1, "resolved", "done");

        var result = Arv(repo, "--format", "toon", "show", "r_1");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: pending\nsummary: first round\nthreads: []\n" + PendingNext,
            result.Stdout);
    }

    [TestMethod]
    public void Show_Toon_BodyWithCommaQuotesAndNewline_IsQuotedAndEscaped()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "s");
        Thread(repo, id.Value, 1, "suggestion", "dir with space/a.txt", 2, 3, "open", "Use \"x\", not y\nsecond line");

        var result = Arv(repo, "show", "r_1");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.Contains(
            result.Stdout,
            "threads[1]{id,type,file,lines,status,body}:\n  t1,suggestion,dir with space/a.txt,2-3,open,\"Use \\\"x\\\", not y\\nsecond line\"\n");
    }

    // ---- JSON ------------------------------------------------------------------------------

    [TestMethod]
    public void Show_Json_WithThreads_LinesAreStrings_NonAsciiAsIs()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "Обробка токена");
        Thread(repo, id.Value, 3, "blocking", "src/Auth/TokenService.cs", 41, 48, "open", "Перевір null, рядок 41");
        Thread(repo, id.Value, 5, "nit", "src/Api/Program.cs", 12, 12, "open", "Rename \"var\"\nplease");
        SetVerdict(repo, id.Value, "changes_requested");

        var result = Arv(repo, "--format", "json", "show");

        Assert.AreEqual(2, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "{\"review\":\"r_1\",\"round\":1,\"verdict\":\"changes_requested\",\"summary\":\"Обробка токена\","
            + "\"threads\":[{\"id\":\"t3\",\"type\":\"blocking\",\"file\":\"src/Auth/TokenService.cs\",\"lines\":\"41-48\",\"status\":\"open\",\"body\":\"Перевір null, рядок 41\"},"
            + "{\"id\":\"t5\",\"type\":\"nit\",\"file\":\"src/Api/Program.cs\",\"lines\":\"12\",\"status\":\"open\",\"body\":\"Rename \\\"var\\\"\\nplease\"}],"
            + "\"next\":\"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"}\n",
            result.Stdout);
        Assert.IsFalse(result.Stdout.Contains("\\u", StringComparison.Ordinal));

        using var doc = JsonDocument.Parse(result.Stdout);
        var root = doc.RootElement;
        CollectionAssert.AreEqual(
            new[] { "review", "round", "verdict", "summary", "threads", "next" },
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual(1, root.GetProperty("round").GetInt32());
        var threads = root.GetProperty("threads");
        Assert.AreEqual(2, threads.GetArrayLength());
        foreach (var thread in threads.EnumerateArray())
        {
            CollectionAssert.AreEqual(
                new[] { "id", "type", "file", "lines", "status", "body" },
                thread.EnumerateObject().Select(p => p.Name).ToArray());
            Assert.AreEqual(JsonValueKind.String, thread.GetProperty("lines").ValueKind);
        }

        Assert.AreEqual("12", threads[1].GetProperty("lines").GetString());
        Assert.AreEqual("Rename \"var\"\nplease", threads[1].GetProperty("body").GetString());
    }

    [TestMethod]
    public void Show_Json_WithoutThreads_HasEmptyArray()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var result = Arv(repo, "--format=json", "show");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "{\"review\":\"r_1\",\"round\":1,\"verdict\":\"pending\",\"summary\":\"first round\",\"threads\":[],"
            + "\"next\":\"Run arv wait r_1 to block until the human verdict.\"}\n",
            result.Stdout);
        using var doc = JsonDocument.Parse(result.Stdout);
        Assert.AreEqual(JsonValueKind.Array, doc.RootElement.GetProperty("threads").ValueKind);
    }

    // ---- human text ------------------------------------------------------------------------

    [TestMethod]
    public void Show_InTerminal_PrintsHumanText_WithFirstLineOfBody()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "Handle token refresh");
        Thread(repo, id.Value, 3, "blocking", "src/Auth/TokenService.cs", 41, 48, "open", "Null check missing, see line 41\r\nmore details");
        Thread(repo, id.Value, 5, "nit", "src/Api/Program.cs", 12, 12, "open", "Rename var");
        SetVerdict(repo, id.Value, "changes_requested");

        // With an id the in-process run needs no HEAD lookup, so the user's git config does not matter.
        var (code, @out, err) = RunInTerminal(repo.Root, "show", "r_1");

        Assert.AreEqual(2, code, err);
        Assert.AreEqual(
            "r_1 round 1: changes_requested\n"
            + "Summary: Handle token refresh\n"
            + "Open threads (2):\n"
            + "  t3 blocking src/Auth/TokenService.cs:41-48  Null check missing, see line 41\n"
            + "  t5 nit      src/Api/Program.cs:12  Rename var\n"
            + "Next: Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\n",
            @out);
    }

    [TestMethod]
    public void Show_InTerminal_NoOpenThreads()
    {
        using var repo = FeatureRepo();
        Submit(repo, "first round");

        var (code, @out, err) = RunInTerminal(repo.Root, "show", "r_1");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(
            "r_1 round 1: pending\nSummary: first round\nOpen threads: none\nNext: Run arv wait r_1 to block until the human verdict.\n",
            @out);
    }

    // ---- verdict note (005, OQ-7) ----------------------------------------------------------

    private static void SetNote(TempGitRepo repo, long review, string? note) =>
        Exec(repo, "UPDATE round SET verdict_note = $p0 WHERE review_id = $p1 AND number = (SELECT max(number) FROM round WHERE review_id = $p1)", (object?)note ?? DBNull.Value, review);

    [TestMethod]
    public void Show_Toon_PrintsNoteAfterVerdict_AndNoteNextWithoutThreads()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        SetVerdict(repo, id.Value, "changes_requested");
        SetNote(repo, id.Value, "Split the service, it does too much");

        var result = Arv(repo, "show");

        Assert.AreEqual(2, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "review: r_1\nround: 1\nverdict: changes_requested\n"
            + "note: \"Split the service, it does too much\"\n"
            + "summary: first round\nthreads: []\n"
            + "next: \"Address the verdict note, then run arv submit -m <summary>.\"\n",
            result.Stdout);
    }

    [TestMethod]
    public void Show_Json_HasNoteOnlyWhenPresent()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        SetVerdict(repo, id.Value, "changes_requested");

        using (var bare = JsonDocument.Parse(Arv(repo, "--format", "json", "show").Stdout))
        {
            Assert.IsFalse(bare.RootElement.TryGetProperty("note", out _));
            Assert.AreEqual("Make the requested changes, then run arv submit -m <summary>.", bare.RootElement.GetProperty("next").GetString());
        }

        SetNote(repo, id.Value, "   ");
        using (var blank = JsonDocument.Parse(Arv(repo, "--format", "json", "show").Stdout))
        {
            Assert.IsFalse(blank.RootElement.TryGetProperty("note", out _));
        }

        SetNote(repo, id.Value, "line one\nline two");
        var result = Arv(repo, "--format", "json", "show");
        StringAssert.Contains(result.Stdout, "\"verdict\":\"changes_requested\",\"note\":\"line one\\nline two\",\"summary\"");
    }

    [TestMethod]
    public void Show_Toon_MultilineNoteIsEscaped_AndThreadsWinOverNoteInNext()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        Thread(repo, id.Value, 1, "nit", "a.txt", 1, 1, "open", "Typo");
        SetVerdict(repo, id.Value, "changes_requested");
        SetNote(repo, id.Value, "line one\nline two");

        var result = Arv(repo, "show");

        StringAssert.Contains(result.Stdout, "verdict: changes_requested\nnote: \"line one\\nline two\"\nsummary: first round\n");
        StringAssert.EndsWith(result.Stdout, "next: \"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"\n");
    }

    [TestMethod]
    public void Show_InTerminal_PrintsFirstLineOfNote()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "first round");
        SetVerdict(repo, id.Value, "changes_requested");
        SetNote(repo, id.Value, "See the thread\r\nmore");

        var (code, @out, err) = RunInTerminal(repo.Root, "show", "r_1");

        Assert.AreEqual(2, code, err);
        Assert.AreEqual(
            "r_1 round 1: changes_requested\nNote: See the thread\nSummary: first round\nOpen threads: none\n"
            + "Next: Address the verdict note, then run arv submit -m <summary>.\n",
            @out);
    }

    // ---- exit codes and next ---------------------------------------------------------------

    [TestMethod]
    [DataRow("pending", 0, "Run arv wait r_1 to block until the human verdict.")]
    [DataRow("approved", 0, "Approved. Commit without changing files.")]
    [DataRow("changes_requested", 2, "Make the requested changes, then run arv submit -m <summary>.")]
    public void Show_ExitCodeAndNext_FollowLatestVerdict(string verdict, int expectedCode, string expectedNext)
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "s");
        SetVerdict(repo, id.Value, verdict);
        if (verdict == "approved")
        {
            SetStatus(repo, id.Value, "approved");
        }

        var result = Arv(repo, "--format", "json", "show");

        Assert.AreEqual(expectedCode, result.ExitCode, result.Stderr);
        using var doc = JsonDocument.Parse(result.Stdout);
        Assert.AreEqual(verdict, doc.RootElement.GetProperty("verdict").GetString());
        Assert.AreEqual(expectedNext, doc.RootElement.GetProperty("next").GetString());
    }

    [TestMethod]
    public void Show_UsesLatestRound()
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "round one");
        SetVerdict(repo, id.Value, "changes_requested");
        repo.WriteFile("a.txt", "two\n");
        Submit(repo, "round two");

        var result = Arv(repo, "show");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stdout, "review: r_1\nround: 2\nverdict: pending\nsummary: round two\n");
    }

    [TestMethod]
    [DataRow("changes_requested", 2)]
    [DataRow("pending", 0)]
    [DataRow("approved", 0)]
    public void Show_ClosedReview_ExitByVerdict_NextSaysClosed(string verdict, int expectedCode)
    {
        using var repo = FeatureRepo();
        var id = Submit(repo, "s");
        SetVerdict(repo, id.Value, verdict);
        SetStatus(repo, id.Value, "closed");

        // Without an id the latest (closed) review of the branch is shown.
        var result = Arv(repo, "show");

        Assert.AreEqual(expectedCode, result.ExitCode, result.Stderr);
        StringAssert.EndsWith(result.Stdout, "next: Review is closed. Run arv submit to start a new review.\n");
        StringAssert.Contains(result.Stdout, "verdict: " + verdict + "\n");
    }

    [TestMethod]
    public void Show_WithoutId_PrefersOpenReviewOverClosedOne()
    {
        using var repo = FeatureRepo();
        var first = Submit(repo, "old review");
        SetStatus(repo, first.Value, "closed");
        repo.WriteFile("a.txt", "two\n");
        var second = Submit(repo, "new review");

        var result = Arv(repo, "show");

        Assert.AreEqual(new ReviewId(2), second);
        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stdout, "review: r_2\nround: 1\n");
    }

    [TestMethod]
    public void Show_WithId_IgnoresCurrentBranch()
    {
        using var repo = FeatureRepo();
        Submit(repo, "on feature");
        repo.RunGit("switch", "--quiet", "main");

        var result = Arv(repo, "show", "r_1");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stdout, "review: r_1\n");
    }

    // ---- errors ----------------------------------------------------------------------------

    [TestMethod]
    public void Show_NoReviewForBranch_Fails()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "show"), "arv: no review for branch 'feature'. Run arv submit -m <summary>.");
    }

    [TestMethod]
    public void Show_NoReview_WithFormatJson_IsTextOnStderr()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "--format", "json", "show"), "arv: no review for branch 'feature'. Run arv submit -m <summary>.");
    }

    [TestMethod]
    [DataRow("r12")]
    [DataRow("r_0")]
    [DataRow("t3")]
    [DataRow("R_1")]
    public void Show_InvalidId_Fails_WithoutCreatingStore(string id)
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "show", id), $"arv: invalid review id '{id}' (expected r_<number>).");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    public void Show_UnknownId_Fails()
    {
        using var repo = FeatureRepo();
        Submit(repo, "s");

        AssertError(Arv(repo, "show", "r_99"), "arv: review r_99 not found.");
    }

    [TestMethod]
    public void Show_DetachedHeadWithoutId_Fails_WithoutCreatingStore()
    {
        using var repo = FeatureRepo();
        repo.RunGit("switch", "--quiet", "--detach", "HEAD");

        AssertError(Arv(repo, "show"), "arv: HEAD is detached; pass a review id.");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    public void Show_DetachedHeadWithId_Works()
    {
        using var repo = FeatureRepo();
        Submit(repo, "s");
        repo.RunGit("switch", "--quiet", "--detach", "HEAD");

        var result = Arv(repo, "show", "r_1");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stdout, "review: r_1\n");
    }

    [TestMethod]
    public void Show_UnexpectedArgument_Fails()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "show", "r_1", "r_2"), "arv: unexpected argument 'r_2' for 'show'. Run 'arv show --help'.");
    }

    [TestMethod]
    public void Help_ListsShow_AndShowHelpPrintsUsage()
    {
        using var repo = FeatureRepo();

        var help = Arv(repo, "--help");
        var usage = Arv(repo, "show", "--help");

        Assert.AreEqual(0, help.ExitCode);
        StringAssert.Contains(help.Stdout, "  show");
        Assert.AreEqual(0, usage.ExitCode, usage.Stderr);
        StringAssert.StartsWith(usage.Stdout, "Usage: arv show [<review-id>]\n");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    // ---- ShowOutput against the contract examples (contracts/cli.md "arv show") -------------

    private static ReviewState ContractState()
    {
        var id = new ReviewId(12);
        ThreadView View(long thread, ThreadType type, string file, int start, int end, ThreadStatus status, string body) => new(
            new ReviewThread(new ThreadId(thread), id, 1, file, Side.New, start, end, type, status, false),
            [new Comment(thread * 10, new ThreadId(thread), 1, Author.Human, body, Ts), new Comment(thread * 10 + 1, new ThreadId(thread), 2, Author.Agent, "reply", Ts)]);

        return new ReviewState(
            new Review(id, "feature", "main", ReviewKind.Code, null, ReviewStatus.Open, Ts),
            [
                new Round(id, 1, "b", "h", "t", "First try", Verdict.ChangesRequested, null, Ts),
                new Round(id, 2, "b", "h", "t", "Handle token refresh", Verdict.ChangesRequested, null, Ts),
            ],
            [
                View(3, ThreadType.Blocking, "src/Auth/TokenService.cs", 41, 48, ThreadStatus.Open, "Null check missing, see line 41"),
                View(4, ThreadType.Suggestion, "src/Other.cs", 1, 1, ThreadStatus.Resolved, "resolved"),
                View(5, ThreadType.Nit, "src/Api/Program.cs", 12, 12, ThreadStatus.Open, "Rename var"),
            ]);
    }

    [TestMethod]
    public void ShowOutput_Toon_MatchesContractExample()
    {
        Assert.AreEqual(
            "review: r_12\n"
            + "round: 2\n"
            + "verdict: changes_requested\n"
            + "summary: Handle token refresh\n"
            + "threads[2]{id,type,file,lines,status,body}:\n"
            + "  t3,blocking,src/Auth/TokenService.cs,41-48,open,\"Null check missing, see line 41\"\n"
            + "  t5,nit,src/Api/Program.cs,12,open,Rename var\n"
            + "next: \"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"\n",
            ShowOutput.Toon(ContractState()));
    }

    [TestMethod]
    public void ShowOutput_Human_MatchesContractExample()
    {
        Assert.AreEqual(
            "r_12 round 2: changes_requested\n"
            + "Summary: Handle token refresh\n"
            + "Open threads (2):\n"
            + "  t3 blocking src/Auth/TokenService.cs:41-48  Null check missing, see line 41\n"
            + "  t5 nit      src/Api/Program.cs:12  Rename var\n"
            + "Next: Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\n",
            ShowOutput.Human(ContractState()));
    }

    [TestMethod]
    public void ShowOutput_Json_MatchesContractExample()
    {
        Assert.AreEqual(
            "{\"review\":\"r_12\",\"round\":2,\"verdict\":\"changes_requested\",\"summary\":\"Handle token refresh\",\"threads\":[{\"id\":\"t3\",\"type\":\"blocking\",\"file\":\"src/Auth/TokenService.cs\",\"lines\":\"41-48\",\"status\":\"open\",\"body\":\"Null check missing, see line 41\"},{\"id\":\"t5\",\"type\":\"nit\",\"file\":\"src/Api/Program.cs\",\"lines\":\"12\",\"status\":\"open\",\"body\":\"Rename var\"}],\"next\":\"Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.\"}\n",
            ShowOutput.Json(ContractState()));
    }

    [TestMethod]
    public void ShowOutput_ReviewWithoutRounds_IsCorruptedData()
    {
        var state = new ReviewState(
            new Review(new ReviewId(1), "feature", "main", ReviewKind.Code, null, ReviewStatus.Open, Ts), [], []);

        var ex = Assert.ThrowsExactly<ArvException>(() => ShowOutput.Toon(state));

        Assert.AreEqual("corrupted data: review r_1 has no rounds", ex.Message);
    }
}
