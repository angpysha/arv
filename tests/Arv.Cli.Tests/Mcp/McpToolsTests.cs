using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Mcp;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.Mcp.McpTestSupport;

namespace Arv.Cli.Tests.Mcp;

/// <summary>
/// T012: the tool surface and its security boundary (FR-010…FR-013, SC-003): exactly six tools, strict argument
/// checks before anything runs, values that look like options stay values, replies are always by the agent.
/// </summary>
[TestClass]
public sealed class McpToolsTests
{
    private static readonly string[] ContractOrder = ["submit", "show", "wait", "reply", "gate", "reviews"];

    [TestMethod]
    public void ToolsList_IsExactlySixToolsInContractOrder_WithClosedSchemas()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);
        var tools = mcp.Client.Request("tools/list").GetProperty("result").GetProperty("tools");

        CollectionAssert.AreEqual(ContractOrder, tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToArray());
        foreach (var tool in tools.EnumerateArray())
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));
            var schema = tool.GetProperty("inputSchema");
            Assert.AreEqual("object", schema.GetProperty("type").GetString());
            Assert.IsFalse(schema.GetProperty("additionalProperties").GetBoolean());
            foreach (var required in schema.GetProperty("required").EnumerateArray())
            {
                Assert.IsTrue(schema.GetProperty("properties").TryGetProperty(required.GetString()!, out _));
            }
        }
    }

    [TestMethod]
    [DataRow("set_verdict")]
    [DataRow("close")]
    [DataRow("init")]
    [DataRow("approve")]
    [DataRow("serve")]
    [DataRow("mcp")]
    [DataRow("Submit")]
    public void ToolsWithoutAMapping_AreUnknown_AndTouchNothing(string name)
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using var mcp = InProcessMcp.Start(repo.Root);

        var (code, message) = RpcError(mcp.Client.Request("tools/call", "{\"name\":\"" + name + "\",\"arguments\":{\"verdict\":\"approved\"}}"));

        Assert.AreEqual(-32602, code);
        Assert.AreEqual("Unknown tool: " + name, message);
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")));
    }

    [TestMethod]
    [DataRow("show", "{\"verbose\":true}", "arv: unknown argument 'verbose' for 'show'.")]
    [DataRow("gate", "{\"hook\":true}", "arv: unknown argument 'hook' for 'gate'.")]
    [DataRow("reply", "{\"thread\":\"t1\",\"message\":\"m\",\"author\":\"human\"}", "arv: unknown argument 'author' for 'reply'.")]
    [DataRow("submit", "{\"summary\":1}", "arv: argument 'summary' must be a string.")]
    [DataRow("submit", "{\"summary\":\"s\",\"target\":[\"main\"]}", "arv: argument 'target' must be a string.")]
    [DataRow("wait", "{\"timeout\":\"5\"}", "arv: argument 'timeout' must be an integer.")]
    [DataRow("wait", "{\"review\":1}", "arv: argument 'review' must be a string.")]
    [DataRow("reply", "{\"thread\":\"t1\",\"message\":\"m\",\"fixed\":\"yes\"}", "arv: argument 'fixed' must be a boolean.")]
    [DataRow("reply", "{\"thread\":\"t1\",\"message\":\"m\",\"fixed\":1}", "arv: argument 'fixed' must be a boolean.")]
    public void ArgumentErrors_AreToolErrors_BeforeAnythingRuns(string tool, string arguments, string expected)
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using var mcp = InProcessMcp.Start(repo.Root);

        var result = CallTool(mcp.Client, tool, arguments);

        Assert.AreEqual(new ToolResult(expected, IsError: true), result);
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")), "argument checks must not create .arv/.");
    }

    [TestMethod]
    public void NullArgument_MeansNotGiven()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        Assert.AreEqual(CallTool(mcp.Client, "show"), CallTool(mcp.Client, "show", "{\"review\":null}"));
        Assert.AreEqual(CallTool(mcp.Client, "show"), CallTool(mcp.Client, "show", "{}"));
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    [DataRow("-x")]
    [DataRow("--format=human")]
    public void OptionLikeReviewId_IsAnId_NotAnOption(string value)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        foreach (var tool in new[] { "show", "wait" })
        {
            var result = CallTool(mcp.Client, tool, "{\"review\":" + Quote(value) + (tool == "wait" ? ",\"timeout\":0" : string.Empty) + "}");
            Assert.IsTrue(result.IsError, result.Text);
            Assert.DoesNotContain("Usage:", result.Text);
            Assert.AreEqual(RunCli(repo.Temp.Root, OutputFormat.Toon, tool, "--", value).Text, result.Text);
        }
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-m")]
    [DataRow("--fixed")]
    public void OptionLikeTexts_AreStoredVerbatim(string value)
    {
        using var repo = FeatureRepo();
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        var submit = CallTool(mcp.Client, "submit", "{\"summary\":" + Quote(value) + "}");
        Assert.IsFalse(submit.IsError, submit.Text);
        var id = repo.Service.FindForBranch("feature")!.Review.Id;
        Assert.AreEqual(value, repo.Service.Get(id).Rounds[^1].Summary);

        var thread = repo.Service.CreateThread(new NewThread(id, 1, "a.txt", Side.New, 1, 1, ThreadType.Question, "Why?", Author.Human));
        var reply = CallTool(mcp.Client, "reply", "{\"thread\":\"t1\",\"message\":" + Quote(value) + "}");
        Assert.IsFalse(reply.IsError, reply.Text);
        var comments = repo.Service.GetThread(thread.Thread.Id).Comments;
        Assert.AreEqual(value, comments[^1].Body);
        Assert.AreEqual(ThreadStatus.Open, repo.Service.GetThread(thread.Thread.Id).Thread.Status, "--fixed in a text must not resolve the thread");
    }

    [TestMethod]
    public void OptionLikeThreadId_IsAnId()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        HumanThread(repo, "Fix this");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        var result = CallTool(mcp.Client, "reply", "{\"thread\":\"--help\",\"message\":\"m\"}");

        Assert.IsTrue(result.IsError);
        Assert.DoesNotContain("Usage:", result.Text);
        Assert.AreEqual(RunCli(repo.Temp.Root, OutputFormat.Toon, "reply", "--message=m", "--", "--help").Text, result.Text);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Reply_IsAlwaysByTheAgent(bool fixedFlag)
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        var thread = HumanThread(repo, "Fix this");
        SetVerdict(repo, Verdict.ChangesRequested);
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        var result = CallTool(mcp.Client, "reply", "{\"thread\":\"t1\",\"message\":\"Done.\",\"fixed\":" + (fixedFlag ? "true" : "false") + "}");

        Assert.IsFalse(result.IsError, result.Text);
        var view = repo.Service.GetThread(thread.Thread.Id);
        Assert.AreEqual(Author.Agent, view.Comments[^1].Author);
        Assert.AreEqual("Done.", view.Comments[^1].Body);
        Assert.AreEqual(fixedFlag ? ThreadStatus.Resolved : ThreadStatus.Open, view.Thread.Status);
        Assert.AreEqual(Verdict.ChangesRequested, repo.Service.Get(thread.Thread.ReviewId).Rounds[^1].Verdict, "reply never changes the verdict");
    }

    [TestMethod]
    public void Results_FollowTheServerFormat()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var toon = InProcessMcp.Start(repo.Temp.Root, OutputFormat.Toon);
        using var json = InProcessMcp.Start(repo.Temp.Root, OutputFormat.Json);

        StringAssert.StartsWith(CallTool(toon.Client, "show").Text, "review: r_1\n", StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(CallTool(json.Client, "show").Text);
        Assert.AreEqual("r_1", doc.RootElement.GetProperty("review").GetString());
    }

    [TestMethod]
    public void ToolCall_ArgumentsNotAnObject_IsInvalidParams()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var (code, message) = RpcError(mcp.Client.Request("tools/call", "{\"name\":\"show\",\"arguments\":[\"r_1\"]}"));

        Assert.AreEqual(-32602, code);
        Assert.AreEqual("Invalid params: arguments must be an object", message);
    }
}
