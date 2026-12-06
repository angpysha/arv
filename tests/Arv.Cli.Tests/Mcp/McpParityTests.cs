using Arv.Cli.Cli;
using Arv.Cli.Mcp;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.Mcp.McpTestSupport;

namespace Arv.Cli.Tests.Mcp;

/// <summary>
/// SC-002 (T013): in every review state the tool text equals the CLI's stdout (exit 0/2/3) or stderr without its
/// final LF (exit 1) for the same arguments, in TOON and in JSON.
/// </summary>
[TestClass]
public sealed class McpParityTests
{
    /// <summary>Calls the tool on a fresh in-process server and compares it with the CLI run of <paramref name="cliArgs"/>.</summary>
    private static ToolResult AssertParity(string cwd, string format, string tool, string? argumentsJson, params string[] cliArgs)
    {
        var outputFormat = ParseFormat(format);
        ToolResult actual;
        using (var mcp = InProcessMcp.Start(cwd, outputFormat))
        {
            actual = CallTool(mcp.Client, tool, argumentsJson);
        }

        var expected = RunCli(cwd, outputFormat, cliArgs);
        Assert.AreEqual(expected, actual, $"tool '{tool}' {argumentsJson} differs from 'arv {string.Join(' ', cliArgs)}' ({format})");
        return actual;
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void NoReview(string format)
    {
        using var repo = FeatureRepo();
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "show", null, "show").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "wait", "{\"timeout\":0}", "wait", "--timeout=0").IsError);
        AssertParity(repo.Temp.Root, format, "gate", null, "gate");
        Assert.IsFalse(AssertParity(repo.Temp.Root, format, "reviews", null, "reviews").IsError);
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Pending_ShowAndWaitWithTimeoutZero(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        AssertParity(repo.Temp.Root, format, "show", null, "show");
        AssertParity(repo.Temp.Root, format, "show", "{\"review\":\"r_1\"}", "show", "--", "r_1");
        var wait = AssertParity(repo.Temp.Root, format, "wait", "{\"timeout\":0}", "wait", "--timeout=0");
        Assert.IsFalse(wait.IsError, "a wait timeout (exit 3) is not a tool error");
        AssertParity(repo.Temp.Root, format, "gate", null, "gate");
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void ChangesRequested_WithThreadsAndNote(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        HumanThread(repo, "Rename this, please.");
        HumanThread(repo, "Комента́р з комою, \"лапками\" і\nновим рядком", 2, 3, ThreadType.Suggestion);
        SetVerdict(repo, Verdict.ChangesRequested, "See the threads.");
        var show = AssertParity(repo.Temp.Root, format, "show", null, "show");
        Assert.IsFalse(show.IsError, "changes_requested (exit 2) is not a tool error");
        AssertParity(repo.Temp.Root, format, "wait", "{\"review\":\"r_1\",\"timeout\":5}", "wait", "--timeout=5", "--", "r_1");
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void ChangesRequested_NoThreads_WithNote(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        SetVerdict(repo, Verdict.ChangesRequested, "Split the change in two.");
        AssertParity(repo.Temp.Root, format, "show", null, "show");
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void ChangesRequested_NoThreads_NoNote(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        SetVerdict(repo, Verdict.ChangesRequested);
        AssertParity(repo.Temp.Root, format, "show", null, "show");
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Approved_GateOpen(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        repo.Approve();
        AssertParity(repo.Temp.Root, format, "show", null, "show");
        AssertParity(repo.Temp.Root, format, "wait", null, "wait");
        var gate = AssertParity(repo.Temp.Root, format, "gate", null, "gate");
        StringAssert.Contains(gate.Text, "open", StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Approved_ThenChanged_GateClosed(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        repo.Approve();
        repo.Temp.WriteFile("a.txt", "changed after approval\n");
        var gate = AssertParity(repo.Temp.Root, format, "gate", null, "gate");
        Assert.IsFalse(gate.IsError, "a closed gate (exit 2) is not a tool error");
        StringAssert.Contains(gate.Text, "closed", StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Closed(string format)
    {
        using var repo = FeatureRepo();
        var submitted = repo.Submit("first round");
        repo.Service.Close(submitted.Review);
        AssertParity(repo.Temp.Root, format, "show", null, "show");
        AssertParity(repo.Temp.Root, format, "reviews", null, "reviews");
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Reply_UnknownThread_EmptyMessage_MissingArguments(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        HumanThread(repo, "Fix this");
        SetVerdict(repo, Verdict.ChangesRequested);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "reply", "{\"thread\":\"t99\",\"message\":\"done\"}", "reply", "--message=done", "--", "t99").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "reply", "{\"thread\":\"t1\",\"message\":\"\"}", "reply", "--message=", "--", "t1").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "reply", "{\"thread\":\"t1\"}", "reply", "--", "t1").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "reply", "{\"message\":\"done\"}", "reply", "--message=done").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "reply", "{\"thread\":\"x7\",\"message\":\"done\"}", "reply", "--message=done", "--", "x7").IsError);
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void InvalidReviewIdAndTimeout(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "show", "{\"review\":\"x1\"}", "show", "--", "x1").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "show", "{\"review\":\"r_99\"}", "show", "--", "r_99").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "wait", "{\"timeout\":1.5}", "wait", "--timeout=1.5").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "wait", "{\"timeout\":-1}", "wait", "--timeout=-1").IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "wait", "{\"timeout\":86401}", "wait", "--timeout=86401").IsError);
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Submit_Unchanged_AndWithoutSummary(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        var unchanged = AssertParity(repo.Temp.Root, format, "submit", "{\"summary\":\"again\"}", "submit", "--message=again");
        Assert.IsFalse(unchanged.IsError);
        Assert.IsTrue(AssertParity(repo.Temp.Root, format, "submit", null, "submit").IsError);
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void Reviews_Several(string format)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        HumanThread(repo, "Fix this");
        SetVerdict(repo, Verdict.ChangesRequested);
        repo.Temp.SwitchNewBranch("fix,гілка");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit("second review");
        repo.Approve();
        AssertParity(repo.Temp.Root, format, "reviews", null, "reviews");
    }

    [TestMethod]
    [DataRow("toon")]
    [DataRow("json")]
    public void NotAGitRepository(string format)
    {
        using var dir = new TempDir();
        Assert.IsTrue(AssertParity(dir.Path, format, "show", null, "show").IsError);
        Assert.IsTrue(AssertParity(dir.Path, format, "reviews", null, "reviews").IsError);
        Assert.IsTrue(AssertParity(dir.Path, format, "gate", null, "gate").IsError);
    }
}
