using System.Diagnostics;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// Done criterion of spec 005 ("wait wakes up after the verdict", SC-002) and SC-003, with
/// <c>arv wait</c> as a separate process and the verdict written by another process's connection.
/// No wall-clock bounds here (tests are repeatable); CPU use while waiting (SC-006) is in Arv.Performance.Tests.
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
    public void Wait_ProcessExitsWithTheVerdict_WrittenByAnotherProcess(Verdict verdict, int expectedCode)
    {
        // The verdict may land before or after the process reaches its polling loop; both must end the
        // wait with the verdict. How fast it wakes is measured in Arv.Performance.Tests.
        using var repo = FeatureRepoWithReview(out var id);
        using var process = StartWait(repo, "r_1", "--timeout", "30");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        using (var s = new OpenedService(repo))
        {
            s.Service.SetVerdict(id, 1, verdict, null);
        }

        Assert.IsTrue(process.WaitForExit(TimeSpan.FromSeconds(30)), "wait did not exit");
        Assert.AreEqual(expectedCode, process.ExitCode, stderr.Result);
        StringAssert.Contains(stdout.Result, "verdict: " + verdict.ToDbString() + "\n");
        Assert.AreEqual(string.Empty, stderr.Result);
    }

    [TestMethod]
    public void Wait_ProcessTimesOut_WithCode3()
    {
        using var repo = FeatureRepoWithReview(out _);

        var result = ArvRepoHelpers.RunArv(repo, "wait", "--timeout", "1");

        Assert.AreEqual(3, result.ExitCode, result.Stderr);
        StringAssert.EndsWith(ArvRepoHelpers.Lf(result.Stdout), "next: No verdict yet. Run arv wait r_1 again.\n");
    }
}
