using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T015 / SC-004 on the native AOT binary: a hook call without commit/push/PR takes ≤ 50 ms (median of
/// 20) and creates no <c>.arv/</c>; a commit decision in an approved repository with 1 000 files takes
/// ≤ 2 s. Slow (builds the binary); enabled only with <c>ARV_PERF_TEST=1</c>. <c>ARV_PERF_BINARY</c> may
/// point at an already published binary; otherwise one is built into a private temp directory.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("perf")]
public sealed class GatePerformanceTests
{
    private const int Runs = 20;
    private const int TrackedFiles = 1_000;
    private const int ChangedFiles = 50;
    private static readonly TimeSpan NoActionBound = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan CommitBound = TimeSpan.FromSeconds(2);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static TempDir? buildDir;
    private static string? binary;

    public TestContext TestContext { get; set; } = null!;

    [ClassCleanup]
    public static void Cleanup() => buildDir?.Dispose();

    private static string Ms(TimeSpan t) => t.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>The AOT binary: <c>ARV_PERF_BINARY</c>, or a fresh build (once per class).</summary>
    private string Binary()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("ARV_PERF_TEST"), "1", StringComparison.Ordinal))
        {
            Assert.Inconclusive("Set ARV_PERF_TEST=1 to run the gate performance tests on the AOT binary.");
        }

        if (binary is not null)
        {
            return binary;
        }

        var given = Environment.GetEnvironmentVariable("ARV_PERF_BINARY");
        if (!string.IsNullOrEmpty(given))
        {
            Assert.IsTrue(File.Exists(given), $"ARV_PERF_BINARY '{given}' does not exist");
            TestContext.WriteLine($"binary: {given} (ARV_PERF_BINARY)");
            return binary = given;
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
        // _IsPublishing, so ArvSkipWeb=true is accepted: the existing web/dist is embedded as is and
        // npm never runs in web/ (another spec may be editing it). The gate does not touch the web UI.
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
        TestContext.WriteLine(string.Create(CultureInfo.InvariantCulture, $"AOT build took {stopwatch.Elapsed.TotalSeconds:F1} s"));

        var path = Path.Combine(outDir, ArvProcess.ExecutableName);
        Assert.IsTrue(File.Exists(path), "AOT binary missing: " + path);
        Assert.IsFalse(File.Exists(Path.Combine(outDir, "arv.dll")), "expected a native single-file binary");
        return binary = path;
    }

    private static Dictionary<string, string?> ChildEnv(TempGitRepo repo) =>
        new(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = repo.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
            ["CLAUDE_PROJECT_DIR"] = repo.Root,
            ["COPILOT_PROJECT_DIR"] = null,
            ["ARV_DEBUG"] = null,
        };

    private static byte[] ClaudePayload(string command, string cwd)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("tool_name", "Bash");
            w.WriteStartObject("tool_input");
            w.WriteString("command", command);
            w.WriteEndObject();
            w.WriteString("cwd", cwd);
            w.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Runs <paramref name="executable"/> <c>gate --hook</c> with <paramref name="stdin"/>; returns code, stdout, stderr and wall time.</summary>
    private static (int Code, string Stdout, string Stderr, TimeSpan Elapsed) Hook(
        string executable, string workingDir, byte[] stdin, IReadOnlyDictionary<string, string?> env)
    {
        var psi = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = Utf8NoBom,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("gate");
        psi.ArgumentList.Add("--hook");
        foreach (var (key, value) in env)
        {
            if (value is null)
            {
                psi.Environment.Remove(key);
            }
            else
            {
                psi.Environment[key] = value;
            }
        }

        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = psi };
        process.Start();

        // Readers first, then stdin.
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardInput.BaseStream.Write(stdin);
        process.StandardInput.Close();
        if (!process.WaitForExit(ArvProcess.DefaultTimeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("arv gate --hook did not exit in time.");
        }

        process.WaitForExit();
        var output = stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();
        stopwatch.Stop();
        return (process.ExitCode, output, error, stopwatch.Elapsed);
    }

    [TestMethod]
    [Timeout(20 * 60 * 1000, CooperativeCancellation = true)]
    public void HookWithoutGatedAction_MedianOf20_Within50Ms_AndCreatesNoArv()
    {
        var exe = Binary();
        using var repo = new GateRepo();
        var payload = ClaudePayload("ls -la", repo.Repo.Root);
        var env = ChildEnv(repo.Temp);

        // Warm-up: OS file cache for the binary; not timed.
        Assert.AreEqual(0, Hook(exe, repo.Repo.Root, payload, env).Code);

        var timings = new double[Runs];
        for (var i = 0; i < Runs; i++)
        {
            var (code, stdout, stderr, elapsed) = Hook(exe, repo.Repo.Root, payload, env);
            Assert.AreEqual(0, code, stdout + stderr);
            Assert.AreEqual(string.Empty, stdout);
            timings[i] = elapsed.TotalMilliseconds;
        }

        Array.Sort(timings);
        var median = TimeSpan.FromMilliseconds((timings[(Runs / 2) - 1] + timings[Runs / 2]) / 2);
        TestContext.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"gate --hook 'ls -la' (ms, sorted): {string.Join(", ", timings.Select(t => t.ToString("F1", CultureInfo.InvariantCulture)))}; median {Ms(median)} ms; bound {Ms(NoActionBound)} ms"));

        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")), "a hook call without commit/push/PR must not create .arv/");
        Assert.IsLessThan(NoActionBound, median, $"median {Ms(median)} ms");
    }

    [TestMethod]
    [Timeout(20 * 60 * 1000, CooperativeCancellation = true)]
    public void CommitDecision_ApprovedRepoWith1000Files_Within2s()
    {
        var exe = Binary();
        using var repo = new TempGitRepo(withInitialCommit: true);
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

        using (var opened = new OpenedService(repo))
        {
            var submitted = opened.Service.Submit("perf", null);
            opened.Service.SetVerdict(submitted.Review, submitted.Round, Verdict.Approved, null);
        }

        var payload = ClaudePayload("git add -A && git commit -m x", repo.Root);
        var env = ChildEnv(repo);

        // Warm-up with a non-gated command (binary in the file cache); the commit decision itself is timed once.
        Assert.AreEqual(0, Hook(exe, repo.Root, ClaudePayload("ls", repo.Root), env).Code);
        var (code, stdout, stderr, elapsed) = Hook(exe, repo.Root, payload, env);

        TestContext.WriteLine($"gate --hook commit decision, {TrackedFiles} files ({ChangedFiles} changed): {Ms(elapsed)} ms; bound {Ms(CommitBound)} ms");
        Assert.AreEqual(0, code, "the timed call must reach the allow path: " + stdout + stderr);
        Assert.AreEqual(string.Empty, stdout);
        Assert.IsLessThan(CommitBound, elapsed, $"commit decision took {Ms(elapsed)} ms");
    }

    private static string FilePath(int i) =>
        string.Create(CultureInfo.InvariantCulture, $"src/m{i / 100:D2}/f{i:D4}.txt");

    private static string Content(int file, int version) =>
        string.Concat(Enumerable.Range(1, 40).Select(line => string.Create(
            CultureInfo.InvariantCulture,
            $"file {file} line {line} {(line == 20 ? "v" + version.ToString(CultureInfo.InvariantCulture) : "same")}\n")));
}
