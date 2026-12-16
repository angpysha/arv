using System.Text;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Core;
using Arv.Core.Gate;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T009: <c>arv gate</c> in-process through <see cref="Dispatcher.Run"/> with an own
/// <see cref="GateCommand"/> (stdin and environment seams). The dispatcher's git runner inherits the
/// process environment, so every run pins <c>GIT_CONFIG_GLOBAL</c>/<c>GIT_CONFIG_NOSYSTEM</c> to the
/// repo's isolated config and clears <c>GIT_DIR</c>, <c>GIT_WORK_TREE</c>, <c>GIT_INDEX_FILE</c>
/// (unless a test sets them) for its duration; hence <see cref="DoNotParallelizeAttribute"/>.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class GateCommandTests
{
    private const string NoReviewReason = "no review for branch 'feature'.";
    private const string Commit = "git commit -m x";

    // ---- harness ---------------------------------------------------------------------------

    private sealed record RunResult(int Code, string Out, string Err);

    private static Func<string, string?> NoEnv => _ => null;

    private static Func<string, string?> Env(string name, string value) =>
        n => string.Equals(n, name, StringComparison.Ordinal) ? value : null;

    private static RunResult Run(
        GateRepo repo,
        string workingDirectory,
        byte[]? stdin,
        Func<string, string?>? environment,
        bool redirected,
        IReadOnlyDictionary<string, string?>? processEnv,
        params string[] args) =>
        Run(repo, workingDirectory, () => new MemoryStream(stdin ?? []), environment, redirected, processEnv, args);

    private static RunResult Run(
        GateRepo repo,
        string workingDirectory,
        Func<Stream> stdin,
        Func<string, string?>? environment,
        bool redirected,
        IReadOnlyDictionary<string, string?>? processEnv,
        params string[] args)
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = repo.Temp.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
            ["CLAUDE_PROJECT_DIR"] = null,
            ["COPILOT_PROJECT_DIR"] = null,
        };
        if (processEnv is not null)
        {
            foreach (var pair in processEnv)
            {
                env[pair.Key] = pair.Value;
            }
        }

        var saved = env.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
        try
        {
            foreach (var pair in env)
            {
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            }

            var @out = new StringWriter();
            var err = new StringWriter();
            var code = Dispatcher.Run(
                args,
                [new GateCommand(stdin, environment ?? NoEnv)],
                new ConsoleIo(@out, err, workingDirectory, _ => null, stdoutIsRedirected: redirected));
            return new RunResult(code, @out.ToString(), err.ToString());
        }
        finally
        {
            foreach (var pair in saved)
            {
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            }
        }
    }

    private static RunResult Gate(GateRepo repo, bool redirected, params string[] args) =>
        Run(repo, repo.Repo.Root, (byte[]?)null, null, redirected, null, args);

    private static RunResult Hook(GateRepo repo, string payload, Func<string, string?>? environment = null, params string[] extraArgs) =>
        Run(repo, repo.Repo.Root, Encoding.UTF8.GetBytes(payload), environment, true, null, ["gate", "--hook", .. extraArgs]);

    private static RunResult PrePush(GateRepo repo, string workingDirectory, string stdin, IReadOnlyDictionary<string, string?>? processEnv = null) =>
        Run(repo, workingDirectory, Encoding.UTF8.GetBytes(stdin), null, true, processEnv, "gate", "--pre-push", "origin", "https://example.invalid/r.git");

    private static string ClaudePayload(string tool, string field, string value, string cwd) =>
        JsonPayload(w =>
        {
            w.WriteString("session_id", "s1");
            w.WriteString("hook_event_name", "PreToolUse");
            w.WriteString("tool_name", tool);
            w.WriteStartObject("tool_input");
            w.WriteString(field, value);
            w.WriteEndObject();
            w.WriteString("cwd", cwd);
        });

    private static string BashPayload(string command, string cwd) => ClaudePayload("Bash", "command", command, cwd);

    private static string JsonPayload(Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            members(w);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void SubmitAndApprove(GateRepo repo)
    {
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Approve();
    }

    private static string Message(string reason, string next) => "arv gate: " + reason + " Next: " + next;

    /// <summary>Asserts the R-OUT-1 deny shape and returns the message.</summary>
    private static string AssertDeny(RunResult result)
    {
        Assert.AreEqual(2, result.Code, result.Err);
        Assert.IsTrue(result.Out.EndsWith('\n'), "stdout must end with a newline");
        Assert.AreEqual(1, result.Out.Count(c => c == '\n'), "stdout must be exactly one line: " + result.Out);
        using var json = JsonDocument.Parse(result.Out);
        var root = json.RootElement;
        Assert.AreEqual("deny", root.GetProperty("permissionDecision").GetString());
        var message = root.GetProperty("permissionDecisionReason").GetString()!;
        var specific = root.GetProperty("hookSpecificOutput");
        Assert.AreEqual("PreToolUse", specific.GetProperty("hookEventName").GetString());
        Assert.AreEqual("deny", specific.GetProperty("permissionDecision").GetString());
        Assert.AreEqual(message, specific.GetProperty("permissionDecisionReason").GetString());
        StringAssert.StartsWith(message, "arv gate: ", StringComparison.Ordinal);
        Assert.AreEqual(message + "\n", result.Err);
        return message;
    }

    private static void AssertAllow(RunResult result)
    {
        Assert.AreEqual(0, result.Code, result.Out + result.Err);
        Assert.AreEqual(string.Empty, result.Out);
        Assert.AreEqual(string.Empty, result.Err);
    }

    private static void AssertFailedDeny(RunResult result, string fragment)
    {
        var message = AssertDeny(result);
        StringAssert.StartsWith(message, "arv gate: the arv gate failed: ", StringComparison.Ordinal);
        StringAssert.Contains(message, fragment, StringComparison.Ordinal);
        StringAssert.EndsWith(message, " Next: " + GateReasons.NextFix, StringComparison.Ordinal);
    }

    // ---- arv gate without a flag (FR-004, FR-005) ------------------------------------------

    [TestMethod]
    public void Plain_NoReview_Toon()
    {
        using var repo = new GateRepo();

        var result = Gate(repo, redirected: true, "gate");

        Assert.AreEqual(2, result.Code, result.Err);
        Assert.AreEqual(
            "gate: closed\nreason: no review for branch 'feature'.\nnext: \"Run arv submit -m <summary>, then wait for the verdict.\"\n",
            result.Out);
        Assert.AreEqual(string.Empty, result.Err);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")), "arv gate must not create .arv/");
    }

    [TestMethod]
    public void Plain_NoReview_Json()
    {
        using var repo = new GateRepo();

        var result = Gate(repo, redirected: true, "--format", "json", "gate");

        Assert.AreEqual(2, result.Code, result.Err);
        Assert.AreEqual(
            "{\"gate\":\"closed\",\"review\":null,\"round\":null,\"reason\":\"no review for branch 'feature'.\",\"next\":\"Run arv submit -m <summary>, then wait for the verdict.\"}\n",
            result.Out);
    }

    [TestMethod]
    public void Plain_NoReview_Human()
    {
        using var repo = new GateRepo();

        var result = Gate(repo, redirected: false, "gate");

        Assert.AreEqual(2, result.Code, result.Err);
        Assert.AreEqual("Gate closed: no review for branch 'feature'.\nNext: Run arv submit -m <summary>, then wait for the verdict.\n", result.Out);
    }

    [TestMethod]
    public void Plain_Approved_AllFormats()
    {
        using var repo = new GateRepo();
        SubmitAndApprove(repo);

        var toon = Gate(repo, redirected: true, "gate");
        Assert.AreEqual(0, toon.Code, toon.Err);
        Assert.AreEqual("gate: open\nreview: r_1\nround: 1\nnext: Approved. Commit without changing files.\n", toon.Out);
        Assert.AreEqual(string.Empty, toon.Err);

        var json = Gate(repo, redirected: true, "--format", "json", "gate");
        Assert.AreEqual(0, json.Code, json.Err);
        Assert.AreEqual(
            "{\"gate\":\"open\",\"review\":\"r_1\",\"round\":1,\"reason\":null,\"next\":\"Approved. Commit without changing files.\"}\n",
            json.Out);

        var human = Gate(repo, redirected: false, "gate");
        Assert.AreEqual(0, human.Code, human.Err);
        Assert.AreEqual("Gate open: r_1 round 1 is approved.\nNext: Approved. Commit without changing files.\n", human.Out);
    }

    [TestMethod]
    public void Plain_ChangedAfterApproval_AllFormats()
    {
        using var repo = new GateRepo();
        SubmitAndApprove(repo);
        repo.Temp.WriteFile("a.txt", "changed\n");

        var toon = Gate(repo, redirected: true, "gate");
        Assert.AreEqual(2, toon.Code, toon.Err);
        Assert.AreEqual(
            "gate: closed\nreview: r_1\nround: 1\nreason: files changed since review r_1 round 1 was approved.\n"
            + "next: \"Run arv submit -m <summary>, then wait for the verdict.\"\n",
            toon.Out);

        var json = Gate(repo, redirected: true, "--format", "json", "gate");
        Assert.AreEqual(2, json.Code, json.Err);
        Assert.AreEqual(
            "{\"gate\":\"closed\",\"review\":\"r_1\",\"round\":1,\"reason\":\"files changed since review r_1 round 1 was approved.\","
            + "\"next\":\"Run arv submit -m <summary>, then wait for the verdict.\"}\n",
            json.Out);

        var human = Gate(repo, redirected: false, "gate");
        Assert.AreEqual(2, human.Code, human.Err);
        Assert.AreEqual(
            "Gate closed: files changed since review r_1 round 1 was approved.\nNext: Run arv submit -m <summary>, then wait for the verdict.\n",
            human.Out);
    }

    [TestMethod]
    public void Plain_ChangesRequested_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.RequestChanges();

        var result = Gate(repo, redirected: true, "gate");

        Assert.AreEqual(2, result.Code, result.Err);
        StringAssert.Contains(result.Out, "reason: review r_1 round 1 has changes requested.\n", StringComparison.Ordinal);
    }

    [TestMethod]
    public void Plain_OutsideGit_IsError()
    {
        using var repo = new GateRepo();
        var plain = Path.Combine(repo.Temp.BaseDirectory, "plain dir");
        Directory.CreateDirectory(plain);

        var result = Run(repo, plain, (byte[]?)null, null, true, null, "gate");

        Assert.AreEqual(1, result.Code);
        StringAssert.StartsWith(result.Err, "arv: ", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, result.Out);
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    public void Help_PrintsUsageAndExitCodes(string flag)
    {
        using var repo = new GateRepo();

        var result = Gate(repo, redirected: true, "gate", flag);

        Assert.AreEqual(0, result.Code, result.Err);
        StringAssert.StartsWith(result.Out, "Usage: arv gate\n", StringComparison.Ordinal);
        StringAssert.Contains(result.Out, "--pre-push <remote> <url>", StringComparison.Ordinal);
        StringAssert.Contains(result.Out, "Exit codes: 0 open, 2 closed, 1 error", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, result.Err);
    }

    [TestMethod]
    public void ExtraArgument_IsError()
    {
        using var repo = new GateRepo();

        var result = Gate(repo, redirected: true, "gate", "extra");

        Assert.AreEqual(1, result.Code);
        Assert.AreEqual("arv: unexpected argument 'extra' for 'gate'. Run 'arv gate --help'.\n", result.Err);
        Assert.AreEqual(string.Empty, result.Out);
    }

    [TestMethod]
    public void UnknownOption_IsError()
    {
        using var repo = new GateRepo();

        var result = Gate(repo, redirected: true, "gate", "--bogus");

        Assert.AreEqual(1, result.Code);
        Assert.AreEqual("arv: unknown option '--bogus' for 'gate'. Run 'arv gate --help'.\n", result.Err);
    }

    // ---- --hook (FR-006…FR-010, R-OUT-1) ---------------------------------------------------

    [TestMethod]
    public void Hook_NoGatedAction_AllowsSilently()
    {
        using var repo = new GateRepo();

        AssertAllow(Hook(repo, BashPayload("ls -la", repo.Repo.Root)));
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void Hook_NoFields_AllowsSilently()
    {
        using var repo = new GateRepo();

        AssertAllow(Hook(repo, "{\"tool_name\":\"Read\",\"tool_input\":{\"limit\":3}}"));
    }

    [TestMethod]
    public void Hook_CommitWithoutReview_Denies()
    {
        using var repo = new GateRepo();

        var message = AssertDeny(Hook(repo, BashPayload(Commit, repo.Repo.Root)));

        Assert.AreEqual(Message(NoReviewReason, GateReasons.NextSubmit), message);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void Hook_CommitApprovedAndStaged_AllowsSilently()
    {
        using var repo = new GateRepo();
        SubmitAndApprove(repo);
        repo.Temp.RunGit("add", "-A");

        AssertAllow(Hook(repo, BashPayload("git add -A && git commit -m x", repo.Repo.Root)));
    }

    [TestMethod]
    public void Hook_FormatOptionIsIgnored()
    {
        using var repo = new GateRepo();
        var payload = Encoding.UTF8.GetBytes(BashPayload(Commit, repo.Repo.Root));

        var plain = Run(repo, repo.Repo.Root, payload, null, true, null, "gate", "--hook");
        var json = Run(repo, repo.Repo.Root, payload, null, false, null, "--format", "toon", "gate", "--hook");

        AssertDeny(plain);
        Assert.AreEqual(plain, json);
    }

    [TestMethod]
    public void Hook_CopilotCamelCasePayload_Denies()
    {
        using var repo = new GateRepo();
        var payload = JsonPayload(w =>
        {
            w.WriteString("toolName", "bash");
            w.WriteString("toolArgs", "{\"command\":\"git commit -m x\",\"description\":\"c\"}");
            w.WriteString("cwd", repo.Repo.Root);
        });

        Assert.AreEqual(Message(NoReviewReason, GateReasons.NextSubmit), AssertDeny(Hook(repo, payload)));
    }

    [TestMethod]
    public void Hook_PowerShellTool_IsGated()
    {
        using var repo = new GateRepo();
        var payload = JsonPayload(w =>
        {
            w.WriteString("toolName", "powershell");
            w.WriteString("toolArgs", JsonPayload(a => a.WriteString("command", "Set-Location .; git commit -m `\"x`\"")));
            w.WriteString("cwd", repo.Repo.Root);
        });

        Assert.AreEqual(Message(NoReviewReason, GateReasons.NextSubmit), AssertDeny(Hook(repo, payload)));
    }

    [TestMethod]
    public void Hook_WriteBashInput_IsGated()
    {
        using var repo = new GateRepo();

        AssertDeny(Hook(repo, ClaudePayload("write_bash", "input", Commit + "\n", repo.Repo.Root)));
    }

    [TestMethod]
    public void Hook_EditProtectedFile_Denies()
    {
        using var repo = new GateRepo();

        var message = AssertDeny(Hook(repo, ClaudePayload("Edit", "file_path", repo.Temp.PathOf(".claude/settings.json"), repo.Repo.Root)));

        Assert.AreEqual(Message("arv protects agent hook configuration ('.claude/settings.json').", GateReasons.NextAskHuman), message);
    }

    [TestMethod]
    public void Hook_EditOrdinaryFile_AllowsSilently()
    {
        using var repo = new GateRepo();

        AssertAllow(Hook(repo, ClaudePayload("Write", "file_path", repo.Temp.PathOf("src/a.cs"), repo.Repo.Root)));
    }

    [TestMethod]
    public void Hook_RelativeCwd_FallsBackToWorkingDirectory()
    {
        using var repo = new GateRepo();
        var plain = Path.Combine(repo.Temp.BaseDirectory, "plain dir");
        Directory.CreateDirectory(plain);
        var payload = Encoding.UTF8.GetBytes(BashPayload(Commit, "relative" + Path.DirectorySeparatorChar + "dir"));

        // From the repository: the relative cwd is ignored and the commit is gated.
        AssertDeny(Run(repo, repo.Repo.Root, payload, null, true, null, "gate", "--hook"));

        // From outside git: nothing to gate.
        AssertAllow(Run(repo, plain, payload, null, true, null, "gate", "--hook"));
    }

    [TestMethod]
    public void Hook_CommitOutsideGit_AllowsSilently()
    {
        using var repo = new GateRepo();
        var plain = Path.Combine(repo.Temp.BaseDirectory, "plain dir");
        Directory.CreateDirectory(plain);

        AssertAllow(Hook(repo, BashPayload(Commit, plain)));
    }

    [TestMethod]
    [DataRow("CLAUDE_PROJECT_DIR")]
    [DataRow("COPILOT_PROJECT_DIR")]
    public void Hook_ProjectDirectoryFromEnvironment_DecidesScope(string variable)
    {
        using var repo = new GateRepo();
        using var foreign = new TempGitRepo(withInitialCommit: true);
        var payload = BashPayload(Commit, repo.Repo.Root);

        // The project is the foreign repository: the commit in this repository is foreign and passes.
        AssertAllow(Hook(repo, payload, Env(variable, foreign.Root)));

        // The project is this repository: the same payload is gated.
        AssertDeny(Hook(repo, payload, Env(variable, repo.Repo.Root)));
    }

    [TestMethod]
    public void Hook_ClaudeProjectDirWinsOverCopilot()
    {
        using var repo = new GateRepo();
        using var foreign = new TempGitRepo(withInitialCommit: true);
        Func<string, string?> env = name => name switch
        {
            "CLAUDE_PROJECT_DIR" => foreign.Root,
            "COPILOT_PROJECT_DIR" => repo.Repo.Root,
            _ => null,
        };

        AssertAllow(Hook(repo, BashPayload(Commit, repo.Repo.Root), env));
    }

    [TestMethod]
    public void Hook_EmptyProjectDirVariable_IsIgnored()
    {
        using var repo = new GateRepo();

        AssertDeny(Hook(repo, BashPayload(Commit, repo.Repo.Root), Env("CLAUDE_PROJECT_DIR", string.Empty)));
    }

    [TestMethod]
    public void Hook_InvalidJson_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        AssertFailedDeny(Hook(repo, "{not json"), "the hook input is not valid JSON");
    }

    [TestMethod]
    public void Hook_EmptyStdin_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        AssertFailedDeny(Hook(repo, string.Empty), "not valid JSON");
    }

    [TestMethod]
    public void Hook_NonObjectJson_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        AssertFailedDeny(Hook(repo, "[1,2]"), "not a JSON object");
    }

    [TestMethod]
    public void Hook_InputOverOneMebibyte_DeniesWithFailure()
    {
        using var repo = new GateRepo();
        var padding = new string(' ', GateCommand.MaxHookInputBytes);

        AssertFailedDeny(Hook(repo, BashPayload("ls", repo.Repo.Root) + padding), "larger than 1 MiB");
    }

    [TestMethod]
    public void Hook_InputOfExactlyOneMebibyte_IsAccepted()
    {
        using var repo = new GateRepo();
        var json = BashPayload("ls", repo.Repo.Root);
        var padded = json + new string(' ', GateCommand.MaxHookInputBytes - Encoding.UTF8.GetByteCount(json));

        AssertAllow(Hook(repo, padded));
    }

    [TestMethod]
    public void Hook_UnknownFlag_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        AssertFailedDeny(Hook(repo, BashPayload("ls", repo.Repo.Root), null, "--bogus"), "'--bogus'");
    }

    [TestMethod]
    public void Hook_WithValue_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        var result = Run(repo, repo.Repo.Root, Encoding.UTF8.GetBytes("{}"), null, true, null, "gate", "--hook=1");

        AssertFailedDeny(result, "'--hook=1'");
    }

    [TestMethod]
    public void Hook_CombinedWithPrePush_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        var result = Run(repo, repo.Repo.Root, Encoding.UTF8.GetBytes("{}"), null, true, null, "gate", "--pre-push", "origin", "url", "--hook");

        AssertFailedDeny(result, "'--pre-push'");
    }

    [TestMethod]
    public void Hook_StdinThrows_DeniesWithFailure()
    {
        using var repo = new GateRepo();

        var result = Run(repo, repo.Repo.Root, () => throw new IOException("stdin is broken"), null, true, null, "gate", "--hook");

        AssertFailedDeny(result, "stdin is broken");
    }

    [TestMethod]
    public void Hook_CorruptDatabase_DeniesWithFailure()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile(".arv/arv.db", "this is not a sqlite database, just some garbage bytes to fill a page\n");

        AssertFailedDeny(Hook(repo, BashPayload(Commit, repo.Repo.Root)), "the arv gate failed");
    }

    // ---- --pre-push (FR-032) ---------------------------------------------------------------

    private static string PushLine(string sha) =>
        "refs/heads/feature " + sha + " refs/heads/feature " + new string('0', 40) + "\r\n";

    [TestMethod]
    public void PrePush_Approved_PassesSilently()
    {
        using var repo = new GateRepo();
        SubmitAndApprove(repo);
        var sha = repo.Temp.Commit("approved");

        var result = PrePush(repo, repo.Repo.Root, PushLine(sha));

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Out);
        Assert.AreEqual(string.Empty, result.Err);
    }

    [TestMethod]
    public void PrePush_Unapproved_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        var sha = repo.Temp.Commit("unreviewed");

        var result = PrePush(repo, repo.Repo.Root, PushLine(sha));

        Assert.AreEqual(2, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Out);
        Assert.AreEqual("arv gate: refs/heads/feature: " + NoReviewReason + " Next: " + GateReasons.NextSubmit + "\n", result.Err);
    }

    [TestMethod]
    public void PrePush_CommitDiffersFromApproval_IsClosed()
    {
        using var repo = new GateRepo();
        SubmitAndApprove(repo);
        repo.Temp.WriteFile("a.txt", "changed\n");
        var sha = repo.Temp.Commit("changed");

        var result = PrePush(repo, repo.Repo.Root, PushLine(sha));

        Assert.AreEqual(2, result.Code, result.Err);
        Assert.AreEqual(
            "arv gate: refs/heads/feature: HEAD contains changes that are not in the approved state of review r_1 round 1. Next: " + GateReasons.NextCommitApproved + "\n",
            result.Err);
    }

    [TestMethod]
    public void PrePush_EmptyStdin_Passes()
    {
        using var repo = new GateRepo();

        var result = PrePush(repo, repo.Repo.Root, string.Empty);

        Assert.AreEqual(0, result.Code, result.Err);
        Assert.AreEqual(string.Empty, result.Err);
    }

    [TestMethod]
    [DataRow(new string[] { "gate", "--pre-push" })]
    [DataRow(new string[] { "gate", "--pre-push", "origin" })]
    public void PrePush_MissingPositionals_IsError(string[] args)
    {
        using var repo = new GateRepo();

        var result = Run(repo, repo.Repo.Root, (byte[]?)null, null, true, null, args);

        Assert.AreEqual(1, result.Code);
        Assert.AreEqual("arv: option '--pre-push' requires <remote> and <url>. Run 'arv gate --help'.\n", result.Err);
    }

    [TestMethod]
    public void PrePush_ExtraPositional_IsError()
    {
        using var repo = new GateRepo();

        var result = Run(repo, repo.Repo.Root, (byte[]?)null, null, true, null, "gate", "--pre-push", "origin", "url", "extra");

        Assert.AreEqual(1, result.Code);
        Assert.AreEqual("arv: unexpected argument 'extra' for 'gate'. Run 'arv gate --help'.\n", result.Err);
    }

    [TestMethod]
    public void PrePush_LinkedWorktreeWithExportedGitDir_UsesTheWorktree()
    {
        using var repo = new GateRepo();
        var worktree = Path.Combine(repo.Temp.BaseDirectory, "linked wt");
        repo.Temp.RunGit("worktree", "add", "--quiet", "-b", "wt-branch", worktree);
        worktree = Path.GetFullPath(repo.Temp.RunGitIn(worktree, "rev-parse", "--show-toplevel").Trim());
        var gitDir = Path.GetFullPath(repo.Temp.RunGitIn(worktree, "rev-parse", "--absolute-git-dir").Trim());
        var hookEnv = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GIT_DIR"] = gitDir };

        // Approve the worktree's branch through its own store, then commit the approved state there.
        var wtRepo = RepoLocator.Locate(worktree, repo.Git);
        File.WriteAllText(Path.Combine(worktree, "w.txt"), "w\n");
        using (var store = ArvStore.Open(wtRepo))
        {
            var service = new ReviewService(wtRepo, store, repo.Git);
            var submitted = service.Submit("wt round", null);
            service.SetVerdict(submitted.Review, submitted.Round, Verdict.Approved, null);
        }

        repo.Temp.RunGitIn(worktree, "add", "-A");
        repo.Temp.RunGitIn(worktree, "commit", "--quiet", "-m", "approved");
        var approvedSha = repo.Temp.RunGitIn(worktree, "rev-parse", "HEAD").Trim();
        var line = "refs/heads/wt-branch " + approvedSha + " refs/heads/wt-branch " + new string('0', 40) + "\n";

        var open = PrePush(repo, worktree, line, hookEnv);
        Assert.AreEqual(0, open.Code, open.Err);
        Assert.AreEqual(string.Empty, open.Err);

        File.WriteAllText(Path.Combine(worktree, "w.txt"), "changed\n");
        repo.Temp.RunGitIn(worktree, "commit", "--quiet", "-am", "changed");
        var changedSha = repo.Temp.RunGitIn(worktree, "rev-parse", "HEAD").Trim();
        var changedLine = "refs/heads/wt-branch " + changedSha + " refs/heads/wt-branch " + new string('0', 40) + "\n";

        var closed = PrePush(repo, worktree, changedLine, hookEnv);
        Assert.AreEqual(2, closed.Code, closed.Err);
        StringAssert.StartsWith(closed.Err, "arv gate: refs/heads/wt-branch: HEAD contains changes that are not in the approved state of review r_1 round 1.", StringComparison.Ordinal);

        // The main work tree's branch has no review: the worktree's store was used, not the main one.
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }
}
