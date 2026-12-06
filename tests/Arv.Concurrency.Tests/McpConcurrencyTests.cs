using Arv.Cli;
using Arv.Cli.Tests;
using Arv.Cli.Tests.Mcp;
using Arv.Core;
using System.Diagnostics;
using System.Globalization;
using Arv.Cli.Mcp;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.Mcp.McpTestSupport;

namespace Arv.Concurrency.Tests;

/// <summary>
/// SC-004 (T017): a long <c>wait</c> does not block other requests; <c>notifications/cancelled</c> ends it without a
/// response; the end of stdin ends the server within a second; concurrent calls stay correct.
/// </summary>
[TestClass]
public sealed class McpConcurrencyTests
{
    [TestInitialize]
    public void RequireConcurrencyTest() => ConcurrencyGate.Require();

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private const string LongWait = "{\"name\":\"wait\",\"arguments\":{\"timeout\":30}}";

    /// <summary>Starts a 30 s <c>wait</c> on a pending review and returns its id and response task.</summary>
    private static (int Id, Task<System.Text.Json.JsonElement> Response) StartLongWait(IMcpClient client)
    {
        var id = client.PeekNextId();
        var response = client.RequestAsync("tools/call", LongWait);
        Thread.Sleep(500);
        Assert.IsFalse(response.IsCompleted, "the wait must still be running");
        return (id, response);
    }

    private static TimeSpan Time(Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        return stopwatch.Elapsed;
    }

    [TestMethod]
    public void DuringWait_PingAndShowAnswerWithinOneSecond()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);
        var (_, wait) = StartLongWait(mcp.Client);

        Assert.IsLessThanOrEqualTo(OneSecond, Time(() => mcp.Client.Request("ping")));
        ToolResult? show = null;
        Assert.IsLessThanOrEqualTo(OneSecond, Time(() => show = CallTool(mcp.Client, "show")));
        StringAssert.Contains(show!.Text, "verdict: pending", StringComparison.Ordinal);

        // The human decides: the wait answers on its own.
        SetVerdict(repo, Verdict.Approved);
        Assert.IsTrue(wait.Wait(TimeSpan.FromSeconds(5)), "the wait did not see the verdict");
        StringAssert.Contains(
            wait.Result.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString(),
            "verdict: approved",
            StringComparison.Ordinal);
    }

    [TestMethod]
    public void CancelledWait_SendsNoResponse_AndTheServerKeepsServing()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);
        var (id, wait) = StartLongWait(mcp.Client);

        mcp.Client.Notify("notifications/cancelled", "{\"requestId\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"reason\":\"user\"}");

        Assert.IsLessThanOrEqualTo(OneSecond, Time(() => mcp.Client.Request("ping")));
        Thread.Sleep(1500);
        Assert.IsFalse(wait.IsCompleted, "a cancelled call must not be answered");
        Assert.IsFalse(
            mcp.Client.AllLines.Any(l => l.Contains("\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",", StringComparison.Ordinal)),
            "no line may answer the cancelled id");
        Assert.AreEqual(0, mcp.Stop(OneSecond + OneSecond));
    }

    [TestMethod]
    public void CancelledWait_WithAStringId()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        var wait = Task.Run(() => mcp.Client.RequestWithId("\"w-1\"", "tools/call", LongWait, TimeSpan.FromSeconds(3)));
        Thread.Sleep(500);
        mcp.Client.Notify("notifications/cancelled", "{\"requestId\":\"w-1\"}");

        Assert.ThrowsExactly<AggregateException>(() => wait.Wait(TimeSpan.FromSeconds(10)));
        Assert.IsInstanceOfType<TimeoutException>(wait.Exception!.InnerException);
        Assert.IsLessThanOrEqualTo(OneSecond, Time(() => mcp.Client.Request("ping")));
    }

    [TestMethod]
    public void CancellingAnUnknownOrFinishedId_IsIgnored()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);
        mcp.Client.Request("ping");

        mcp.Client.Notify("notifications/cancelled", "{\"requestId\":1}");
        mcp.Client.Notify("notifications/cancelled", "{\"requestId\":\"nope\"}");
        mcp.Client.Notify("notifications/cancelled", "{}");
        mcp.Client.Notify("notifications/cancelled");

        Assert.IsLessThanOrEqualTo(OneSecond, Time(() => mcp.Client.Request("ping")));
        Assert.IsFalse(mcp.Client.TryNextLine(TimeSpan.FromMilliseconds(300), out var extra), "notifications get no answer: " + extra);
    }

    [TestMethod]
    public void EndOfStdinDuringWait_InProcess_ReturnsZeroWithinOneSecond()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);
        var (_, wait) = StartLongWait(mcp.Client);

        var code = -1;
        Assert.IsLessThanOrEqualTo(OneSecond + TimeSpan.FromMilliseconds(250), Time(() => code = mcp.Stop(TimeSpan.FromSeconds(5))));
        Assert.AreEqual(0, code);
        Assert.IsFalse(wait.IsCompletedSuccessfully, "an interrupted call is not answered");
    }

    [TestMethod]
    public void EndOfStdinDuringWait_Apphost_ExitsZeroWithinOneSecond()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = repo.Temp.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        };
        using var mcp = McpProcess.Start(repo.Repo.Root, environment: env);
        mcp.Client.Request("initialize", "{\"protocolVersion\":\"2025-11-25\"}");
        StartLongWait(mcp.Client);

        var code = -1;
        var elapsed = Time(() => code = mcp.Stop(TimeSpan.FromSeconds(10)));

        Assert.AreEqual(0, code, mcp.Stderr);
        Assert.IsLessThanOrEqualTo(OneSecond + TimeSpan.FromMilliseconds(500), elapsed, $"exit took {elapsed}");
        Assert.AreEqual(string.Empty, mcp.Stderr);
    }

    [TestMethod]
    public void ConcurrentSubmits_ProduceConsistentRounds()
    {
        using var repo = FeatureRepo();
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        var first = mcp.Client.RequestAsync("tools/call", "{\"name\":\"submit\",\"arguments\":{\"summary\":\"one\"}}");
        var second = mcp.Client.RequestAsync("tools/call", "{\"name\":\"submit\",\"arguments\":{\"summary\":\"two\"}}");
        Assert.IsTrue(Task.WaitAll([first, second], TimeSpan.FromSeconds(30)));

        foreach (var response in new[] { first.Result, second.Result })
        {
            var result = response.GetProperty("result");
            Assert.IsFalse(result.GetProperty("isError").GetBoolean(), result.ToString());
            StringAssert.StartsWith(result.GetProperty("content")[0].GetProperty("text").GetString(), "review: r_1\nround: 1\n", StringComparison.Ordinal);
        }

        var reviews = repo.Service.List();
        Assert.HasCount(1, reviews);
        Assert.AreEqual(1, reviews[0].LatestRound.Number, "the same work tree submitted twice is one round");
    }

    [TestMethod]
    public void ConcurrentCalls_EachGetsItsOwnResponse()
    {
        using var repo = FeatureRepo();
        repo.Submit("first round");
        using var mcp = InProcessMcp.Start(repo.Temp.Root);

        var calls = Enumerable.Range(0, 8)
            .Select(i => mcp.Client.RequestAsync("tools/call", i % 2 == 0 ? "{\"name\":\"show\"}" : "{\"name\":\"reviews\"}"))
            .ToArray();

        Assert.IsTrue(Task.WaitAll(calls, TimeSpan.FromSeconds(30)));
        for (var i = 0; i < calls.Length; i++)
        {
            var text = calls[i].Result.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
            StringAssert.StartsWith(text, i % 2 == 0 ? "review: r_1\n" : "reviews[1]", StringComparison.Ordinal);
        }
    }
}
