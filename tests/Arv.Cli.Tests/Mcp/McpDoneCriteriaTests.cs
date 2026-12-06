using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Gate;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.Mcp.McpTestSupport;

namespace Arv.Cli.Tests.Mcp;

/// <summary>
/// SC-001 (T014): the whole review cycle through the <c>arv mcp</c> apphost — submit, changes requested, wait,
/// reply fixed, submit, approved, wait, gate — after which a real commit passes the agent gate hook.
/// </summary>
[TestClass]
public sealed class McpDoneCriteriaTests
{
    private const string Commit = "git add -A && git commit -m x";

    [TestMethod]
    public void FullCycle_OnlyThroughMcpTools_ThenTheCommitPassesTheGate()
    {
        using var repo = FeatureRepo();
        var env = ChildEnv(repo);
        using var mcp = McpProcess.Start(repo.Repo.Root, environment: env);
        var client = mcp.Client;
        client.Request("initialize", "{\"protocolVersion\":\"2025-11-25\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}");
        client.Notify("notifications/initialized");

        // Round 1.
        var submit = CallTool(client, "submit", "{\"summary\":\"Add a.txt\"}");
        Assert.IsFalse(submit.IsError, submit.Text);
        StringAssert.StartsWith(submit.Text, "review: r_1\nround: 1\n", StringComparison.Ordinal);

        // The human asks for a change in one thread (the UI/REST path writes through ReviewService).
        var id = repo.Service.FindForBranch("feature")!.Review.Id;
        var thread = repo.Service.CreateThread(new NewThread(id, 1, "a.txt", Side.New, 2, 2, ThreadType.Blocking, "Say three.", Author.Human));
        repo.Service.SetVerdict(id, 1, Verdict.ChangesRequested, null);

        var changes = CallTool(client, "wait", "{\"timeout\":10}");
        Assert.IsFalse(changes.IsError, changes.Text);
        StringAssert.Contains(changes.Text, "verdict: changes_requested\n", StringComparison.Ordinal);
        StringAssert.Contains(changes.Text, "t1,blocking,a.txt,2,open,Say three.", StringComparison.Ordinal);

        // The agent fixes the file, answers the thread and submits again.
        repo.Temp.WriteFile("a.txt", "one\nthree\nthree\n");
        var reply = CallTool(client, "reply", "{\"thread\":\"t1\",\"message\":\"Changed to three.\",\"fixed\":true}");
        Assert.IsFalse(reply.IsError, reply.Text);
        StringAssert.Contains(reply.Text, "status: resolved\n", StringComparison.Ordinal);
        var resubmit = CallTool(client, "submit", "{\"summary\":\"Fix t1\"}");
        Assert.IsFalse(resubmit.IsError, resubmit.Text);
        StringAssert.StartsWith(resubmit.Text, "review: r_1\nround: 2\n", StringComparison.Ordinal);

        // The human approves round 2.
        repo.Service.SetVerdict(id, 2, Verdict.Approved, null);
        var approvedTree = repo.Service.Get(id).Rounds[^1].TreeHash;

        var approved = CallTool(client, "wait", "{\"timeout\":10}");
        StringAssert.Contains(approved.Text, "verdict: approved\n", StringComparison.Ordinal);
        var gate = CallTool(client, "gate");
        Assert.IsFalse(gate.IsError, gate.Text);
        StringAssert.StartsWith(gate.Text, "gate: open\n", StringComparison.Ordinal);

        Assert.AreEqual(0, mcp.Stop(TimeSpan.FromSeconds(10)), mcp.Stderr);
        Assert.AreEqual(string.Empty, mcp.Stderr);

        // The agent's shell commit: the gate hook allows it, and HEAD is exactly the approved state.
        var hook = ArvStdinProcess.Run(repo.Repo.Root, ["gate", "--hook"], HookPayload(repo.Repo.Root, Commit), env);
        Assert.AreEqual(0, hook.ExitCode, hook.Stdout + hook.Stderr);
        Assert.AreEqual(0, hook.StdoutBytes.Length, "allow prints nothing: " + hook.Stdout);
        repo.Temp.RunGit("add", "-A");
        repo.Temp.RunGit("commit", "--quiet", "-m", "x");
        Assert.AreEqual(approvedTree, TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "HEAD"));

        // Database: two rounds, the thread resolved with the agent's comment.
        var state = repo.Service.Get(id);
        Assert.HasCount(2, state.Rounds);
        var view = repo.Service.GetThread(thread.Thread.Id);
        Assert.AreEqual(ThreadStatus.Resolved, view.Thread.Status);
        Assert.AreEqual(Author.Agent, view.Comments[^1].Author);
        Assert.AreEqual("Changed to three.", view.Comments[^1].Body);
    }

    private static Dictionary<string, string?> ChildEnv(GateRepo repo) => new(StringComparer.Ordinal)
    {
        ["GIT_CONFIG_GLOBAL"] = repo.Temp.GitEnvironment["GIT_CONFIG_GLOBAL"],
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["GIT_DIR"] = null,
        ["GIT_WORK_TREE"] = null,
        ["GIT_INDEX_FILE"] = null,
        ["CLAUDE_PROJECT_DIR"] = repo.Repo.Root,
        ["COPILOT_PROJECT_DIR"] = null,
    };

    private static byte[] HookPayload(string cwd, string command)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("session_id", "s1");
            w.WriteString("cwd", cwd);
            w.WriteString("hook_event_name", "PreToolUse");
            w.WriteString("tool_name", "Bash");
            w.WriteStartObject("tool_input");
            w.WriteString("command", command);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return buffer.ToArray();
    }
}
