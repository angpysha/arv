using System.Text;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Gate;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T014: the done criterion without live agents (SC-001), end to end through the apphost (SC-002), and
/// SC-007 (no <c>arv gate</c> call changes the work tree, index, refs or HEAD). The flow mirrors
/// quickstart.md: <c>arv init</c> → change → <c>arv submit</c> → the agent's commit is denied → human
/// approval → the same commit is allowed → the real <c>git add -A</c>/<c>git commit</c> yields exactly
/// the approved tree → push allowed → a later change is denied. Each agent payload shape runs the whole
/// flow, with the agent's project variable set to the repo root and the other one cleared (the suite may
/// itself run inside an agent session).
/// </summary>
[TestClass]
public sealed class GateDoneCriteriaTests
{
    /// <summary>Claude Code's default commit form: a quoted <c>$(cat &lt;&lt;'EOF' … EOF)</c> message.</summary>
    private const string ClaudeDefaultCommit =
        "git add -A && git commit -m \"$(cat <<'EOF'\nchange a\n\nCo-Authored-By: x\nEOF\n)\"";

    private const string PlainCommit = "git add -A && git commit -m x";
    private const string Push = "git push origin feature";

    private static Dictionary<string, string?> ChildEnv(GateRepo repo, string shape)
    {
        var copilot = !string.Equals(shape, "claude", StringComparison.Ordinal);
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = repo.Temp.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
            ["CLAUDE_PROJECT_DIR"] = copilot ? null : repo.Repo.Root,
            ["COPILOT_PROJECT_DIR"] = copilot ? repo.Repo.Root : null,
        };
    }

    private static byte[] Json(Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            members(w);
            w.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static byte[] Payload(string shape, string command, string cwd) => shape switch
    {
        "claude" => Json(w =>
        {
            w.WriteString("session_id", "s1");
            w.WriteString("cwd", cwd);
            w.WriteString("hook_event_name", "PreToolUse");
            w.WriteString("tool_name", "Bash");
            w.WriteStartObject("tool_input");
            w.WriteString("command", command);
            w.WriteEndObject();
        }),
        "copilot-camel" => Json(w =>
        {
            w.WriteNumber("timestamp", 1731850000000);
            w.WriteString("cwd", cwd);
            w.WriteString("toolName", "bash");
            w.WriteString("toolArgs", Encoding.UTF8.GetString(Json(a => a.WriteString("command", command))));
        }),
        "copilot-pascal" => Json(w =>
        {
            w.WriteString("hook_event_name", "PreToolUse");
            w.WriteString("cwd", cwd);
            w.WriteString("tool_name", "bash");
            w.WriteStartObject("tool_input");
            w.WriteString("command", command);
            w.WriteEndObject();
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
    };

    private static ProcessResult Arv(GateRepo repo, string shape, IReadOnlyDictionary<string, string?>? extra, params string[] args)
    {
        var env = ChildEnv(repo, shape);
        if (extra is not null)
        {
            foreach (var pair in extra)
            {
                env[pair.Key] = pair.Value;
            }
        }

        return ArvProcess.RunExecutable(ArvProcess.ApphostPath, repo.Repo.Root, args, env, ArvProcess.DefaultTimeout);
    }

    /// <summary>Runs <c>arv gate --hook</c> and checks that the call left the repository untouched (SC-007).</summary>
    private static StdinProcessResult Hook(GateRepo repo, string shape, string command)
    {
        var before = repo.Temp.Snapshot(excludeArvRefs: true);
        var result = ArvStdinProcess.Run(repo.Repo.Root, ["gate", "--hook"], Payload(shape, command, repo.Repo.Root), ChildEnv(repo, shape));
        Assert.AreEqual(before, repo.Temp.Snapshot(excludeArvRefs: true), "arv gate --hook changed the repository (SC-007)");
        return result;
    }

    private static string AssertDeny(StdinProcessResult result)
    {
        Assert.AreEqual(2, result.ExitCode, result.Stdout + result.Stderr);
        using var json = JsonDocument.Parse(result.StdoutBytes);
        Assert.AreEqual("deny", json.RootElement.GetProperty("permissionDecision").GetString());
        var reason = json.RootElement.GetProperty("permissionDecisionReason").GetString()!;
        Assert.AreEqual(reason, json.RootElement.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString());
        Assert.AreEqual(reason + "\n", result.Stderr);
        return reason;
    }

    private static void AssertAllow(StdinProcessResult result)
    {
        Assert.AreEqual(0, result.ExitCode, result.Stdout + result.Stderr);
        Assert.AreEqual(0, result.StdoutBytes.Length, "allow must print nothing: " + result.Stdout);
        Assert.AreEqual(string.Empty, result.Stderr);
    }

    [TestMethod]
    [DataRow("claude", ClaudeDefaultCommit)]
    [DataRow("claude", PlainCommit)]
    [DataRow("copilot-camel", ClaudeDefaultCommit)]
    [DataRow("copilot-pascal", PlainCommit)]
    public void UnapprovedCommitIsDenied_ApprovedSameStatePasses_LaterChangeIsDenied(string shape, string commit)
    {
        using var repo = new GateRepo();
        var remote = Path.Combine(repo.Temp.BaseDirectory, "remote with space.git");
        repo.Temp.RunGitIn(repo.Temp.BaseDirectory, "init", "--quiet", "--bare", remote);
        repo.Temp.RunGit("remote", "add", "origin", remote);

        // arv init writes only into the repository: an isolated HOME stays empty (SC-005/SC-007).
        var home = Path.Combine(repo.Temp.BaseDirectory, "home");
        Directory.CreateDirectory(home);
        var homeEnv = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["HOME"] = home,
            ["XDG_CONFIG_HOME"] = null,
        };
        if (OperatingSystem.IsWindows())
        {
            homeEnv["USERPROFILE"] = home;
        }

        var init = Arv(repo, shape, homeEnv, "init");
        Assert.AreEqual(0, init.ExitCode, init.Stdout + init.Stderr);
        Assert.IsEmpty(Directory.EnumerateFileSystemEntries(home), "arv init must not write outside the repository");

        repo.Temp.WriteFile("a.txt", "change a\n");

        // No review yet.
        Assert.AreEqual(
            "arv gate: no review for branch 'feature'. Next: " + GateReasons.NextSubmit,
            AssertDeny(Hook(repo, shape, commit)));

        var submit = Arv(repo, shape, null, "submit", "-m", "x");
        Assert.AreEqual(0, submit.ExitCode, submit.Stdout + submit.Stderr);

        // Submitted, waiting for the human.
        StringAssert.StartsWith(
            AssertDeny(Hook(repo, shape, commit)),
            "arv gate: review r_1 round 1 is waiting for a verdict. Next: ",
            StringComparison.Ordinal);

        // The human approves (the UI/REST path writes the same verdict through ReviewService).
        var state = repo.Service.FindForBranch("feature") ?? throw new AssertFailedException("no review for feature");
        var round = state.Rounds[^1];
        repo.Service.SetVerdict(state.Review.Id, round.Number, Verdict.Approved, null);
        var approvedTree = round.TreeHash;

        AssertAllow(Hook(repo, shape, commit));

        // What the agent then runs: the commit contains exactly the approved state, without .arv/.
        repo.Temp.RunGit("add", "-A");
        repo.Temp.RunGit("commit", "--quiet", "-m", "x");
        Assert.AreEqual(approvedTree, TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "HEAD"));

        // .arv/.gitignore does not ignore itself, so git add -A commits it (spec Edge Cases); nothing else of .arv/.
        Assert.AreEqual(".arv/.gitignore", repo.Temp.RunGit("ls-tree", "-r", "--name-only", "HEAD", "--", ".arv").Trim());

        AssertAllow(Hook(repo, shape, Push));

        // A change after the approval closes the gate again.
        repo.Temp.WriteFile("a.txt", "change a again\n");
        StringAssert.StartsWith(
            AssertDeny(Hook(repo, shape, commit)),
            "arv gate: files changed since review r_1 round 1 was approved.",
            StringComparison.Ordinal);
    }
}
