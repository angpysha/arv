using System.Diagnostics;
using System.Globalization;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Performance.Tests;

/// <summary>
/// SC-007: <c>submit</c> with 1 000 tracked files and 50 changed under 2 s, <c>show</c> under 300 ms.
/// This test runs the debug apphost, so the bounds are ×3 (6 s and 900 ms); the exact numbers come
/// from the AOT binary by hand (quickstart.md). Only the arv process is timed, not the repo setup.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("perf")]
public sealed class CliPerformanceTests
{
    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    private const int TrackedFiles = 1_000;
    private const int ChangedFiles = 50;
    private const double DebugFactor = 3;
    private static readonly TimeSpan SubmitBound = TimeSpan.FromSeconds(2 * DebugFactor);
    private static readonly TimeSpan ShowBound = TimeSpan.FromMilliseconds(300 * DebugFactor);

    public TestContext TestContext { get; set; } = null!;

    private static string Content(int file, int version) =>
        string.Concat(Enumerable.Range(1, 40).Select(line => string.Create(
            CultureInfo.InvariantCulture,
            $"file {file} line {line} {(line == 20 ? "v" + version.ToString(CultureInfo.InvariantCulture) : "same")}\n")));

    private static string FilePath(int i) =>
        string.Create(CultureInfo.InvariantCulture, $"src/m{i / 100:D2}/f{i:D4}.txt");

    private static (ProcessResult Result, TimeSpan Elapsed) Timed(TempGitRepo repo, params string[] args)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = RunArv(repo, args);
        stopwatch.Stop();
        return (result, stopwatch.Elapsed);
    }

    private static string Ms(TimeSpan t) => t.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture);

    [TestMethod]
    [Timeout(5 * 60 * 1000, CooperativeCancellation = true)]
    public void Submit_And_Show_On1000Files50Changed_StayWithinDebugBounds()
    {
        using var repo = new TempGitRepo();
        for (var i = 0; i < TrackedFiles; i++)
        {
            repo.WriteFile(FilePath(i), Content(i, 1));
        }

        repo.Commit("1000 files");
        repo.SwitchNewBranch("feature");
        for (var i = 0; i < ChangedFiles; i++)
        {
            var file = i * (TrackedFiles / ChangedFiles);
            repo.WriteFile(FilePath(file), Content(file, 2));
        }

        // Warm the OS file cache for the apphost and runtime; not timed.
        Assert.AreEqual(0, RunArv(repo, "--version").ExitCode);

        var (submit, submitTime) = Timed(repo, "submit", "-m", "perf");
        Assert.AreEqual(0, submit.ExitCode, submit.Stderr);
        StringAssert.StartsWith(Lf(submit.Stdout), "review: r_1\nround: 1\nfiles: 50\n");

        var (show, showTime) = Timed(repo, "show");
        Assert.AreEqual(0, show.ExitCode, show.Stderr);
        StringAssert.Contains(Lf(show.Stdout), "round: 1\n");

        TestContext.WriteLine($"submit: {Ms(submitTime)} ms (bound {Ms(SubmitBound)} ms); show: {Ms(showTime)} ms (bound {Ms(ShowBound)} ms)");
        Assert.IsLessThan(SubmitBound, submitTime, $"submit took {Ms(submitTime)} ms");
        Assert.IsLessThan(ShowBound, showTime, $"show took {Ms(showTime)} ms");
    }
}
