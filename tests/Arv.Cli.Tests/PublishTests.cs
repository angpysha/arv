using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// Native AOT publication checks (FR-002, FR-003, FR-032, SC-001..SC-003). Slow; enabled only with
/// <c>ARV_PUBLISH_TEST=1</c>.
/// </summary>
[TestClass]
public sealed partial class PublishTests
{
    private const int TimingRuns = 5;
    private const double LocalThresholdMs = 100;
    private const double CiThresholdMs = 500;

    public TestContext TestContext { get; set; } = null!;

    [GeneratedRegex(@"IL[0-9]{4}")]
    private static partial Regex IlWarning();

    [GeneratedRegex(@"^arv \d+\.\d+\.\d+(\+[0-9a-f]{7})?\n$")]
    private static partial Regex VersionLine();

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);

    [TestMethod]
    [Timeout(20 * 60 * 1000, CooperativeCancellation = true)]
    public void AotPublish_ProducesSingleWarningFreeExecutable_ThatStartsQuickly()
    {
        RequirePublishPrerequisites();

        var repoRoot = RepoRootFinder.Find();
        using var work = new TempDir();
        var outDir = Path.Combine(work.Path, "out");
        var rid = RuntimeInformation.RuntimeIdentifier;

        // 1. Publish (builds web/ automatically, FR-027).
        var stopwatch = Stopwatch.StartNew();
        var publish = Publish(repoRoot, work.Path, outDir);
        stopwatch.Stop();
        var log = publish.Stdout + publish.Stderr;
        TestContext.WriteLine(Inv($"dotnet publish -r {rid} took {stopwatch.Elapsed.TotalSeconds:F1} s"));

        Assert.AreEqual(0, publish.ExitCode, $"dotnet publish failed:\n{log}");
        var ilMatches = IlWarning().Matches(log);
        Assert.IsEmpty(ilMatches, $"publish log contains trim/AOT diagnostics:\n{log}");
        Assert.IsTrue(File.Exists(Path.Combine(repoRoot, "web", "dist", "index.html")), "publish must build web/dist");

        RemainingChecks(outDir, work.Path);
    }

    [TestMethod]
    [Timeout(20 * 60 * 1000, CooperativeCancellation = true)]
    public void Publish_WithSkipWeb_IsRejected()
    {
        RequirePublishPrerequisites();

        var repoRoot = RepoRootFinder.Find();
        using var work = new TempDir();
        var publish = Publish(repoRoot, work.Path, Path.Combine(work.Path, "out"), "-p:ArvSkipWeb=true");

        Assert.AreNotEqual(0, publish.ExitCode, "publish with ArvSkipWeb=true must fail (FR-029)");
        StringAssert.Contains(publish.Stdout + publish.Stderr, "ArvSkipWeb=true is not allowed for publish");
    }

    private static void RequirePublishPrerequisites()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("ARV_PUBLISH_TEST"), "1", StringComparison.Ordinal))
        {
            Assert.Inconclusive("Set ARV_PUBLISH_TEST=1 to run the native AOT publish test.");
        }

        var npm = OperatingSystem.IsWindows() ? "npm.cmd" : "npm";
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (!path.Split(Path.PathSeparator).Any(dir => dir.Length > 0 && File.Exists(Path.Combine(dir, npm))))
        {
            Assert.Inconclusive("Publishing builds web/ and needs Node.js/npm in PATH.");
        }
    }

    private static ProcessResult Publish(string repoRoot, string workDir, string outDir, params string[] extra)
    {
        var artifactsDir = Path.Combine(workDir, "artifacts");
        var rid = RuntimeInformation.RuntimeIdentifier;
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(dotnet) || !File.Exists(dotnet))
        {
            dotnet = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        }

        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in Environment.GetEnvironmentVariables().Keys.Cast<string>())
        {
            // Variables inherited from an outer MSBuild/dotnet test invocation would steer the nested build.
            if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("MSBUILD", StringComparison.Ordinal))
            {
                env[key] = null;
            }
        }

        return ArvProcess.RunExecutable(
            dotnet,
            repoRoot,
            [
                "publish", Path.Combine(repoRoot, "src", "Arv.Cli"),
                "-c", "Release",
                "-r", rid,
                "-o", outDir,
                "--artifacts-path", artifactsDir,
                "-nologo",
                .. extra,
            ],
            env,
            TimeSpan.FromMinutes(15));
    }

    private void RemainingChecks(string outDir, string workPath)
    {
        // 2. Exactly one executable file (debug symbols excluded).
        var exeName = ArvProcess.ExecutableName;
        var files = Directory.EnumerateFileSystemEntries(outDir)
            .Select(Path.GetFileName)
            .Where(name => name is not null
                && !name.EndsWith(".dSYM", StringComparison.OrdinalIgnoreCase)
                && !name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                && !name.EndsWith(".dbg", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        CollectionAssert.AreEqual(new[] { exeName }, files, $"publish output: {string.Join(", ", files)}");

        var binary = Path.Combine(outDir, exeName);
        TestContext.WriteLine(Inv($"binary size: {new FileInfo(binary).Length / 1024.0 / 1024.0:F2} MiB ({new FileInfo(binary).Length} bytes)"));

        // 3. A copy in an empty directory answers --version.
        var isolated = Path.Combine(workPath, "empty");
        Directory.CreateDirectory(isolated);
        var copy = Path.Combine(isolated, exeName);
        File.Copy(binary, copy);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(copy, File.GetUnixFileMode(binary));
        }

        var first = ArvProcess.RunExecutable(copy, isolated, ["--version"], null, TimeSpan.FromSeconds(30));
        Assert.AreEqual(0, first.ExitCode, first.Stderr);
        Assert.MatchesRegex(VersionLine(), first.Stdout);
        TestContext.WriteLine($"--version: {first.Stdout.TrimEnd()}");

        // 4. Startup time: median of five runs after the warm-up above.
        var timings = new double[TimingRuns];
        for (var i = 0; i < TimingRuns; i++)
        {
            var sw = Stopwatch.StartNew();
            var run = ArvProcess.RunExecutable(copy, isolated, ["--version"], null, TimeSpan.FromSeconds(30));
            sw.Stop();
            Assert.AreEqual(0, run.ExitCode, run.Stderr);
            timings[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(timings);
        var median = timings[TimingRuns / 2];
        var threshold = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")) ? LocalThresholdMs : CiThresholdMs;
        TestContext.WriteLine(Inv(
            $"--version timings (ms, sorted): {string.Join(", ", timings.Select(t => Inv($"{t:F1}")))}; median {median:F1} ms; threshold {threshold} ms"));
        Assert.IsLessThan(threshold, median, Inv($"median --version time {median:F1} ms exceeds {threshold} ms"));

        Assert.IsEmpty(
            Directory.EnumerateFileSystemEntries(isolated).Where(p => !string.Equals(p, copy, StringComparison.Ordinal)),
            "--version must not create files next to the binary.");
    }
}
