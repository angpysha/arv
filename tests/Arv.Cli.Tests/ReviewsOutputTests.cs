using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Mcp;
using Arv.Cli.Output;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.Mcp.McpTestSupport;

namespace Arv.Cli.Tests;

/// <summary>T010: <c>ReviewsCommand</c> / <see cref="ReviewsOutput"/> (specs/010-mcp/contracts/mcp.md "<c>reviews</c>").</summary>
[TestClass]
public sealed class ReviewsOutputTests
{
    [TestMethod]
    public void Empty_Toon()
    {
        using var repo = FeatureRepo();

        var result = RunCli(repo.Temp.Root, OutputFormat.Toon, "reviews");

        Assert.IsFalse(result.IsError, result.Text);
        Assert.AreEqual("reviews: []\nnext: " + ReviewsOutput.NextEmpty + "\n", result.Text);
    }

    [TestMethod]
    public void Empty_Json()
    {
        using var repo = FeatureRepo();

        var result = RunCli(repo.Temp.Root, OutputFormat.Json, "reviews");

        Assert.AreEqual("{\"reviews\":[],\"next\":\"" + ReviewsOutput.NextEmpty + "\"}\n", result.Text);
    }

    [TestMethod]
    public void Several_Toon_NewestFirst_WithCommaAndNonAsciiBranch()
    {
        using var repo = Several();

        var result = RunCli(repo.Temp.Root, OutputFormat.Toon, "reviews");

        Assert.AreEqual(
            "reviews[2]{id,branch,target,status,round,verdict,open}:\n"
            + "  r_2,\"fix,гілка\",main,approved,1,approved,0\n"
            + "  r_1,feature,main,open,2,pending,1\n"
            + "next: " + ReviewsOutput.NextShow + "\n",
            result.Text);
    }

    [TestMethod]
    public void Several_Json()
    {
        using var repo = Several();

        var result = RunCli(repo.Temp.Root, OutputFormat.Json, "reviews");

        using var doc = JsonDocument.Parse(result.Text);
        var reviews = doc.RootElement.GetProperty("reviews");
        Assert.AreEqual(2, reviews.GetArrayLength());
        var first = reviews[0];
        Assert.AreEqual("r_2", first.GetProperty("id").GetString());
        Assert.AreEqual("fix,гілка", first.GetProperty("branch").GetString());
        Assert.AreEqual("main", first.GetProperty("target").GetString());
        Assert.AreEqual("approved", first.GetProperty("status").GetString());
        Assert.AreEqual(1, first.GetProperty("round").GetInt32());
        Assert.AreEqual("approved", first.GetProperty("verdict").GetString());
        Assert.AreEqual(0, first.GetProperty("open").GetInt32());
        Assert.AreEqual(2, reviews[1].GetProperty("round").GetInt32());
        Assert.AreEqual(1, reviews[1].GetProperty("open").GetInt32());
        Assert.AreEqual(ReviewsOutput.NextShow, doc.RootElement.GetProperty("next").GetString());
        CollectionAssert.AreEqual(
            new[] { "reviews", "next" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        StringAssert.Contains(result.Text, "гілка", StringComparison.Ordinal);
    }

    [TestMethod]
    public void Help_And_UnexpectedArgument()
    {
        using var repo = FeatureRepo();

        StringAssert.StartsWith(RunCli(repo.Temp.Root, OutputFormat.Toon, "reviews", "--help").Text, "Usage: arv reviews\n", StringComparison.Ordinal);
        Assert.AreEqual(
            new ToolResult("arv: unexpected argument 'x' for 'reviews'. Run 'arv reviews --help'.", IsError: true),
            RunCli(repo.Temp.Root, OutputFormat.Toon, "reviews", "x"));
    }

    [TestMethod]
    public void NotInTheCliRegistry()
    {
        Assert.IsFalse(CommandRegistry.All.Any(c => c.Name == "reviews"), "reviews is reached only through MCP.");
    }

    /// <summary>r_1 on <c>feature</c> (round 2 pending, one open thread), r_2 on <c>fix,гілка</c> (approved).</summary>
    private static GateRepo Several()
    {
        var repo = FeatureRepo();
        repo.Submit("first round");
        HumanThread(repo, "Fix this");
        SetVerdict(repo, Verdict.ChangesRequested);
        repo.Temp.WriteFile("a.txt", "fixed\n");
        repo.Submit("second round");
        repo.Temp.SwitchNewBranch("fix,гілка");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit("other review");
        repo.Approve();
        return repo;
    }
}
