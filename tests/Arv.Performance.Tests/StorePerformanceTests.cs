using System.Diagnostics;
using Arv.Core;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Performance.Tests;

/// <summary>The first <c>ArvStore.Open</c> (creating <c>.arv/</c>, the database and migrations) under 1 s (moved from <c>StoreOpenTests</c>).</summary>
[TestClass]
public sealed class StorePerformanceTests
{
    private static readonly Git Git = new();

    public TestContext TestContext { get; set; } = null!;

    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    [TestMethod]
    public void FirstOpen_Under1s()
    {
        using var repo = new TempGitRepo();
        var info = RepoLocator.Locate(repo.Root, Git);

        var stopwatch = Stopwatch.StartNew();
        using (ArvStore.Open(info))
        {
        }

        stopwatch.Stop();
        TestContext.WriteLine($"first ArvStore.Open: {stopwatch.Elapsed.TotalMilliseconds:F1} ms (bound 1000 ms)");
        Assert.IsLessThan(1000.0, stopwatch.Elapsed.TotalMilliseconds);
    }
}
