using System.Diagnostics;
using System.Globalization;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Lessons;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Performance.Tests;

/// <summary>
/// 007 plan, Performance Goals: <c>arv lesson list</c> over 500 lesson files under 200 ms. This test runs the debug
/// apphost, so the bound is ×3 (600 ms); the exact number comes from the AOT binary by hand. Only the arv process is timed.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("perf")]
public sealed class LessonListPerformanceTests
{
    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    private const int Lessons = 500;
    private static readonly TimeSpan Bound = TimeSpan.FromMilliseconds(200 * 3);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [Timeout(5 * 60 * 1000, CooperativeCancellation = true)]
    public void List_On500Lessons_StaysWithinDebugBound()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var directory = new LessonDirectory(repo.Root);
        for (var i = 0; i < Lessons; i++)
        {
            var n = i.ToString(CultureInfo.InvariantCulture);
            var model = LessonFile.CreateNew(
                "Lesson " + n,
                "Body of lesson " + n + "\nwith a second line.",
                new LessonOccurrence("2026-11-25", "3f9a0c1b2d4e", new ReviewId(1), new ThreadId(i + 1), "feature", "src/a.cs", 1, 2));
            directory.WriteAtomic("lesson-" + n, LessonFile.Render(model));
        }

        // Warm the OS file cache for the apphost and runtime; not timed.
        Assert.AreEqual(0, RunArv(repo, "--version").ExitCode);

        var stopwatch = Stopwatch.StartNew();
        var result = RunArv(repo, "lesson", "list");
        stopwatch.Stop();

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stdout.Replace("\r\n", "\n", StringComparison.Ordinal), "lessons[500]{id,count,title,file}:\n");
        var ms = stopwatch.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture);
        TestContext.WriteLine($"lesson list: {ms} ms (bound {Bound.TotalMilliseconds} ms)");
        Assert.IsLessThan(Bound, stopwatch.Elapsed, $"lesson list took {ms} ms");
    }
}
