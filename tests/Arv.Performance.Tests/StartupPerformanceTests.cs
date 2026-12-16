using System.Globalization;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Performance.Tests;

/// <summary>
/// Startup of the native AOT binary (001 SC-003, moved from <c>PublishTests</c>): a copy in an empty directory
/// answers <c>--version</c> with a median under 100 ms over five runs after a warm-up.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class StartupPerformanceTests
{
    private const int Runs = 5;
    private const double BoundMs = 100;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [Timeout(20 * 60 * 1000, CooperativeCancellation = true)]
    public void Version_MedianOf5_Under100ms()
    {
        var binary = AotBinary.Get(TestContext);
        using var work = new TempDir();
        var copy = Path.Combine(work.Path, ArvProcess.ExecutableName);
        File.Copy(binary, copy);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(copy, File.GetUnixFileMode(binary));
        }

        // Warm-up (OS file cache); not timed.
        Assert.AreEqual(0, ArvProcess.RunExecutable(copy, work.Path, ["--version"], null, TimeSpan.FromSeconds(30)).ExitCode);

        var timings = new double[Runs];
        for (var i = 0; i < Runs; i++)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var run = ArvProcess.RunExecutable(copy, work.Path, ["--version"], null, TimeSpan.FromSeconds(30));
            stopwatch.Stop();
            Assert.AreEqual(0, run.ExitCode, run.Stderr);
            timings[i] = stopwatch.Elapsed.TotalMilliseconds;
        }

        Array.Sort(timings);
        var median = timings[Runs / 2];
        TestContext.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"--version timings (ms, sorted): {string.Join(", ", timings.Select(t => t.ToString("F1", CultureInfo.InvariantCulture)))}; median {median:F1} ms; bound {BoundMs} ms"));
        Assert.IsLessThan(BoundMs, median, string.Create(CultureInfo.InvariantCulture, $"median --version time {median:F1} ms exceeds {BoundMs} ms"));
    }
}
