using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Arv.Cli.Daemon;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;
using Microsoft.Extensions.FileProviders;

namespace Arv.Performance.Tests;

/// <summary>
/// Performance budgets (T022): review state with 20 threads and a 50-file round diff answer in
/// &lt; 300 ms (SC-006); the daemon starts in &lt; 1 s (SC-003). Medians after a warm-up.
/// </summary>
[TestClass]
public sealed class DaemonPerformanceTests
{
    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    private const int Samples = 5;
    private static readonly TimeSpan ApiBudget = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan StartBudget = TimeSpan.FromSeconds(1);

    [TestMethod]
    [TestCategory("Performance")]
    public async Task ReviewState_With20Threads_IsUnder300ms()
    {
        await using var d = await TestDaemon.StartAsync(prepare: repo => repo.WriteFile("big.txt", Lines(60)));
        for (var i = 0; i < 20; i++)
        {
            var line = (i * 2) + 1;
            d.Service.CreateThread(new NewThread(
                new ReviewId(1), 1, "big.txt", Side.New, line, line + 1, ThreadType.Question,
                "Question " + i.ToString(CultureInfo.InvariantCulture), Author.Human));
        }

        Assert.HasCount(20, d.Service.Get(new ReviewId(1)).Threads);

        var median = await MedianAsync(d, "/api/reviews/r_1", r =>
            Assert.AreEqual(20, r.Root.GetProperty("threads").GetArrayLength()));

        Assert.IsLessThan(ApiBudget, median, $"median {median.TotalMilliseconds:F1} ms");
    }

    [TestMethod]
    [TestCategory("Performance")]
    public async Task RoundDiff_With50Files_IsUnder300ms()
    {
        await using var d = await TestDaemon.StartAsync(prepare: repo =>
        {
            for (var i = 0; i < 49; i++)
            {
                repo.WriteFile(Path.Combine("src", "f" + i.ToString("D2", CultureInfo.InvariantCulture) + ".txt"), Lines(30));
            }
        });

        // a.txt (default) + 49 new files = 50 changed files.
        Assert.HasCount(50, d.Service.GetRoundDiff(new ReviewId(1), 1).Files);

        var median = await MedianAsync(d, "/api/reviews/r_1/rounds/1/diff", r =>
            Assert.AreEqual(50, r.Root.GetProperty("files").GetArrayLength()));

        Assert.IsLessThan(ApiBudget, median, $"median {median.TotalMilliseconds:F1} ms");
    }

    [TestMethod]
    [TestCategory("Performance")]
    public async Task DaemonStart_OnPort0_IsUnder1s()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using var opened = new OpenedService(repo);
        var options = new DaemonOptions
        {
            Repo = opened.Info,
            Store = opened.Store,
            Git = opened.Git,
            Port = 0,
            WebFiles = new NullFileProvider(),
        };

        // Warm-up: JIT and first-time host initialisation are not part of the budget.
        await using (var warm = await DaemonHost.StartAsync(options))
        {
            Assert.AreNotEqual(0, warm.Port);
        }

        var watch = Stopwatch.StartNew();
        var daemon = await DaemonHost.StartAsync(options);
        watch.Stop();
        await using (daemon)
        {
            Assert.AreNotEqual(0, daemon.Port);
            Assert.IsLessThan(StartBudget, watch.Elapsed, $"start took {watch.Elapsed.TotalMilliseconds:F1} ms");

            using var client = new HttpClient { BaseAddress = new Uri(daemon.Url) };
            using var response = await client.GetAsync(new Uri("/api/reviews", UriKind.Relative));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private static async Task<TimeSpan> MedianAsync(TestDaemon d, string path, Action<ApiResponse> check)
    {
        using (var warm = await d.GetAsync(path))
        {
            Assert.AreEqual(HttpStatusCode.OK, warm.Status, warm.Body);
            check(warm);
        }

        var times = new List<TimeSpan>(Samples);
        for (var i = 0; i < Samples; i++)
        {
            var watch = Stopwatch.StartNew();
            using var r = await d.GetAsync(path);
            watch.Stop();
            Assert.AreEqual(HttpStatusCode.OK, r.Status, r.Body);
            times.Add(watch.Elapsed);
        }

        times.Sort();
        return times[Samples / 2];
    }

    private static string Lines(int count)
    {
        var sb = new StringBuilder();
        for (var i = 1; i <= count; i++)
        {
            sb.Append("line ").Append(i.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return sb.ToString();
    }
}
