using System.Diagnostics;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Performance.Tests;

/// <summary>
/// 005 SC-006 (waiting costs ≤ 1% of a core), moved from <c>WaitProcessTests</c>: an idle <c>arv wait</c>
/// process uses under 200 ms of CPU in its first 4 s (the bound is loose to absorb process start-up).
/// </summary>
[TestClass]
public sealed class WaitPerformanceTests
{
    /// <summary>Performance tests run only with ARV_PERF_TEST=1.</summary>
    [TestInitialize]
    public void RequirePerfTest() => PerfGate.Require();

    [TestMethod]
    public void Wait_IdleWaiting_UsesLittleCpu()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\n");
        using (var s = new OpenedService(repo))
        {
            s.Service.Submit("first round", null);
        }

        var info = new ProcessStartInfo(ArvProcess.ApphostPath)
        {
            WorkingDirectory = repo.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "wait", "r_1", "--timeout", "5" })
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var (key, value) in repo.GitEnvironment)
        {
            info.Environment[key] = value;
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("arv did not start");
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();

        // Sample while the process still runs: some platforms refuse TotalProcessorTime after exit.
        Thread.Sleep(4000);
        Assert.IsFalse(process.HasExited, "wait exited early");
        var cpu = process.TotalProcessorTime;
        Assert.IsTrue(process.WaitForExit(TimeSpan.FromSeconds(15)));
        Assert.AreEqual(3, process.ExitCode);
        Assert.IsTrue(cpu < TimeSpan.FromMilliseconds(200), $"wait used {cpu} of CPU in its first 4 s");
    }
}
