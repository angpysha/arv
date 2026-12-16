using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Output;
using Arv.Cli.Tests.TestSupport;
using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Performance.Tests;

/// <summary>
/// SC-006: <c>arv reply</c> under 300 ms. Like <see cref="PerformanceTests"/>, this runs the debug
/// apphost, so the bound is ×3 (900 ms) and applies to the median of 5 runs after a warm-up run.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("perf")]
public sealed class ReplyPerformanceTests
{
    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    private const int Runs = 5;
    private const double DebugFactor = 3;
    private static readonly TimeSpan ReplyBound = TimeSpan.FromMilliseconds(300 * DebugFactor);

    public TestContext TestContext { get; set; } = null!;

    private static string Ms(TimeSpan t) => t.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture);

    [TestMethod]
    [Timeout(5 * 60 * 1000, CooperativeCancellation = true)]
    public void Reply_MedianOf5Runs_StaysWithinDebugBound()
    {
        using var repo = ReplyTestSupport.FeatureRepo();
        var id = ReplyTestSupport.Submit(repo, "perf");
        for (var i = 1; i <= Runs + 1; i++)
        {
            ReplyTestSupport.Thread(repo, id.Value, i, "open");
        }

        // Warm-up (OS file cache for the apphost and runtime); not timed.
        Assert.AreEqual(0, ReplyTestSupport.Arv(repo, "reply", "t" + (Runs + 1).ToString(CultureInfo.InvariantCulture), "-m", "warm-up").ExitCode);

        var times = new List<TimeSpan>();
        for (var i = 1; i <= Runs; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            var result = ReplyTestSupport.Arv(repo, "reply", "t" + i.ToString(CultureInfo.InvariantCulture), "-m", "fixed", "--fixed");
            stopwatch.Stop();
            Assert.AreEqual(0, result.ExitCode, result.Stderr);
            times.Add(stopwatch.Elapsed);
        }

        times.Sort();
        var median = times[Runs / 2];
        TestContext.WriteLine($"reply: median {Ms(median)} ms of [{string.Join(", ", times.Select(Ms))}] (bound {Ms(ReplyBound)} ms)");
        Assert.IsLessThan(ReplyBound, median, $"reply median took {Ms(median)} ms");
    }
}
