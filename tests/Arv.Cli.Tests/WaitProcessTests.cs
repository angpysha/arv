using System.Diagnostics;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// Done criterion of spec 005 ("wait wakes up after the verdict", SC-002) and SC-003, with
/// <c>arv wait</c> as a separate process and the verdict written by another process's connection.
/// CPU use while waiting (SC-006) is measured in Arv.Performance.Tests.
/// </summary>
[TestClass]
public sealed class WaitProcessTests
{
    private static TempGitRepo FeatureRepoWithReview(out ReviewId id)
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\n");
        using var s = new OpenedService(repo);
        id = s.Service.Submit("first round", null).Review;
        return repo;
    }

    private static Process StartWait(TempGitRepo repo, params string[] args)
    {
        var info = new ProcessStartInfo(ArvProcess.ApphostPath)
        {
            WorkingDirectory = repo.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("wait");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var (key, value) in repo.GitEnvironment)
        {
            info.Environment[key] = value;
        }

        return Process.Start(info) ?? throw new InvalidOperationException("arv did not start");
    }

    [TestMethod]
    [DataRow(Verdict.Approved, 0)]
    [DataRow(Verdict.ChangesRequested, 2)]
    public void Wait_ProcessWakesWithinOneSecondOfVerdict_FiveTimesInARow(Verdict verdict, int expectedCode)
    {
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var repo = FeatureRepoWithReview(out var id);
            using var process = StartWait(repo, "r_1", "--timeout", "30");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            Thread.Sleep(1500); // let the process start and reach the polling loop
            Assert.IsFalse(process.HasExited, $"attempt {attempt}: wait exited before the verdict: {stderr.Result}");

            using (var s = new OpenedService(repo))
            {
                s.Service.SetVerdict(id, 1, verdict, null);
            }

            var written = Stopwatch.StartNew();
            Assert.IsTrue(process.WaitForExit(TimeSpan.FromSeconds(10)), $"attempt {attempt}: wait did not exit");
            var latency = written.Elapsed;

            Assert.AreEqual(expectedCode, process.ExitCode, $"attempt {attempt}: {stderr.Result}");
            Assert.IsTrue(latency < TimeSpan.FromSeconds(1), $"attempt {attempt}: woke {latency} after the verdict");
            StringAssert.Contains(stdout.Result, "verdict: " + verdict.ToDbString() + "\n");
            Assert.AreEqual(string.Empty, stderr.Result);
        }
    }

    [TestMethod]
    public void Wait_ProcessTimesOut_WithCode3_InTwoToThreeSeconds()
    {
        using var repo = FeatureRepoWithReview(out _);
        var sw = Stopwatch.StartNew();

        var result = ArvRepoHelpers.RunArv(repo, "wait", "--timeout", "2");

        Assert.AreEqual(3, result.ExitCode, result.Stderr);
        Assert.IsTrue(sw.Elapsed >= TimeSpan.FromSeconds(2) && sw.Elapsed < TimeSpan.FromSeconds(3.5), $"took {sw.Elapsed}");
        StringAssert.EndsWith(ArvRepoHelpers.Lf(result.Stdout), "next: No verdict yet. Run arv wait r_1 again.\n");
    }
}
