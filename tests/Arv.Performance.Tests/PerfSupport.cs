using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Performance.Tests;

/// <summary>
/// Performance tests are not unit tests: they run only with <c>ARV_PERF_TEST=1</c>
/// (<c>ARV_PERF_TEST=1 dotnet test tests/Arv.Performance.Tests</c>); otherwise every test is Inconclusive, so a
/// plain <c>dotnet test</c> and CI stay unit-only. Each test has one bound, with no CI/local split.
/// </summary>
internal static class PerfGate
{
    public const string Variable = "ARV_PERF_TEST";

    public static bool Enabled => string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal);

    public static void Require()
    {
        if (!Enabled)
        {
            Assert.Inconclusive($"Set {Variable}=1 to run the performance tests (tests/Arv.Performance.Tests).");
        }
    }
}

/// <summary>
/// The native AOT binary for tests that measure it: <c>ARV_PERF_BINARY</c> when set, otherwise built once per
/// test run into a private temp directory (removed at assembly cleanup).
/// </summary>
[TestClass]
public static class AotBinary
{
    private static readonly Lock Gate = new();
    private static TempDir? buildDir;
    private static string? binary;

    [AssemblyCleanup]
    public static void Cleanup() => buildDir?.Dispose();

    internal static string Get(TestContext context)
    {
        PerfGate.Require();
        lock (Gate)
        {
            return binary ??= Resolve(context);
        }
    }

    private static string Resolve(TestContext context)
    {
        var given = Environment.GetEnvironmentVariable("ARV_PERF_BINARY");
        if (!string.IsNullOrEmpty(given))
        {
            Assert.IsTrue(File.Exists(given), $"ARV_PERF_BINARY '{given}' does not exist");
            context.WriteLine($"binary: {given} (ARV_PERF_BINARY)");
            return given;
        }

        buildDir = new TempDir();
        var outDir = Path.Combine(buildDir.Path, "out");
        var repoRoot = RepoRootFinder.Find();
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(dotnet) || !File.Exists(dotnet))
        {
            dotnet = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        }

        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in Environment.GetEnvironmentVariables().Keys.Cast<string>())
        {
            // Variables inherited from an outer MSBuild/dotnet test invocation would steer the nested build.
            if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase))
            {
                env[key] = null;
            }
        }

        // 'dotnet build -t:Publish' produces the same native AOT binary as 'dotnet publish' but without
        // _IsPublishing, so ArvSkipWeb=true is accepted: the existing web/dist is embedded as is and npm never
        // runs in web/. None of the measured paths touch the web UI.
        var stopwatch = Stopwatch.StartNew();
        var build = ArvProcess.RunExecutable(
            dotnet,
            repoRoot,
            [
                "build", Path.Combine(repoRoot, "src", "Arv.Cli"),
                "-c", "Release",
                "-r", RuntimeInformation.RuntimeIdentifier,
                "-t:Publish",
                "-p:ArvSkipWeb=true",
                "-p:PublishDir=" + outDir + Path.DirectorySeparatorChar,
                "--artifacts-path", Path.Combine(buildDir.Path, "artifacts"),
                "-nologo",
            ],
            env,
            TimeSpan.FromMinutes(15));
        stopwatch.Stop();
        Assert.AreEqual(0, build.ExitCode, "AOT build failed:\n" + build.Stdout + build.Stderr);
        context.WriteLine(string.Create(CultureInfo.InvariantCulture, $"AOT build took {stopwatch.Elapsed.TotalSeconds:F1} s"));

        var path = Path.Combine(outDir, ArvProcess.ExecutableName);
        Assert.IsTrue(File.Exists(path), "AOT binary missing: " + path);
        Assert.IsFalse(File.Exists(Path.Combine(outDir, "arv.dll")), "expected a native single-file binary");
        return path;
    }
}
