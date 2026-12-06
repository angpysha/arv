using System.Diagnostics;
using System.Globalization;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Performance.Tests;

/// <summary>
/// 003 SC-004 latency (moved from <c>EventsApiTests</c>, which keeps the "event arrives" check): a commit by a
/// separate <c>arv submit</c> process reaches the event stream within 1 s, 10 times.
/// </summary>
[TestClass]
public sealed class EventLatencyPerformanceTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(1);

    public TestContext TestContext { get; set; } = null!;

    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    [TestMethod]
    public async Task SubmitFromAnotherProcess_ArrivesWithinOneSecond()
    {
        await using var d = await TestDaemon.StartAsync();
        await using var sse = await d.OpenEventsAsync();
        var worst = TimeSpan.Zero;

        for (var i = 0; i < 10; i++)
        {
            d.Repo.WriteFile("a.txt", "a\nb\nc\n" + i.ToString(CultureInfo.InvariantCulture) + "\n");
            var result = ArvRepoHelpers.RunArv(d.Repo, "submit", "-m", "x");
            var exited = Stopwatch.StartNew();
            Assert.AreEqual(0, result.ExitCode, result.Stderr);

            var frame = await sse.NextEventAsync(Wait);
            var latency = exited.Elapsed;
            Assert.AreEqual("round.created", frame.Event);
            Assert.IsLessThan(Bound, latency, $"repetition {i}: {latency.TotalMilliseconds} ms");
            if (latency > worst)
            {
                worst = latency;
            }
        }

        TestContext.WriteLine("SC-004 worst latency: " + worst.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");
    }
}
