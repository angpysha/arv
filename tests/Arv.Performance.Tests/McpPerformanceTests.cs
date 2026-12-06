using System.Diagnostics;
using System.Globalization;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;
using static Arv.Cli.Tests.Mcp.McpTestSupport;

namespace Arv.Performance.Tests;

/// <summary>SC-006 (T018): <c>show</c> through the <c>arv mcp</c> apphost answers within 1 s in a repository with 50 reviews.</summary>
[TestClass]
public sealed class McpPerformanceTests
{
    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    private const int Reviews = 50;
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(1);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Show_And_Reviews_With50Reviews_AnswerWithinOneSecond()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using (var opened = new OpenedService(repo))
        {
            for (var i = 1; i <= Reviews; i++)
            {
                var n = i.ToString(CultureInfo.InvariantCulture);
                repo.SwitchNewBranch("feature-" + n);
                repo.WriteFile("f" + n + ".txt", "review " + n + "\n");
                opened.Service.Submit("review " + n, "main");
            }
        }

        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = repo.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        };
        using var mcp = McpProcess.Start(repo.Root, environment: env);
        mcp.Client.Request("initialize", "{\"protocolVersion\":\"2025-11-25\"}");

        var stopwatch = Stopwatch.StartNew();
        var current = CallTool(mcp.Client, "show");
        var showCurrent = stopwatch.Elapsed;

        stopwatch.Restart();
        var byId = CallTool(mcp.Client, "show", "{\"review\":\"r_25\"}");
        var showById = stopwatch.Elapsed;

        stopwatch.Restart();
        var list = CallTool(mcp.Client, "reviews");
        var reviews = stopwatch.Elapsed;

        TestContext.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"show (current branch): {showCurrent.TotalMilliseconds:F0} ms; show r_25: {showById.TotalMilliseconds:F0} ms; reviews: {reviews.TotalMilliseconds:F0} ms"));

        StringAssert.StartsWith(current.Text, "review: r_50\n", StringComparison.Ordinal);
        StringAssert.StartsWith(byId.Text, "review: r_25\n", StringComparison.Ordinal);
        StringAssert.StartsWith(list.Text, "reviews[50]{", StringComparison.Ordinal);
        StringAssert.Contains(list.Text, "\n  r_50,feature-50,main,open,1,pending,0\n", StringComparison.Ordinal);
        Assert.IsLessThanOrEqualTo(Bound, showCurrent, $"show took {showCurrent}");
        Assert.IsLessThanOrEqualTo(Bound, showById, $"show r_25 took {showById}");
        Assert.IsLessThanOrEqualTo(Bound, reviews, $"reviews took {reviews}");
        Assert.AreEqual(0, mcp.Stop(TimeSpan.FromSeconds(10)), mcp.Stderr);
    }
}
