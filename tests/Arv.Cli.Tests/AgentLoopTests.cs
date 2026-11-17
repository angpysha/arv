using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Cli.Tests;

/// <summary>
/// SC-007 (005): the agent's loop end to end through the <c>arv</c> process on real git; the human
/// side (thread, verdicts) goes through the core operations that REST (003) will expose.
/// </summary>
[TestClass]
public sealed class AgentLoopTests
{
    [TestMethod]
    public void SubmitWaitReplySubmitWait_ReachesApproval()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\nTWO\n");

        var submit = RunArv(repo, "submit", "-m", "first");
        Assert.AreEqual(0, submit.ExitCode, submit.Stderr);
        StringAssert.EndsWith(Lf(submit.Stdout), "next: Run arv wait r_1 to block until the human verdict.\n");

        using (var s = new OpenedService(repo))
        {
            s.Service.CreateThread(new NewThread(new ReviewId(1), 1, "a.txt", Side.New, 2, 2, ThreadType.Blocking, "Why upper case?", Author.Human));
            s.Service.SetVerdict(new ReviewId(1), 1, Verdict.ChangesRequested, null);
        }

        var wait1 = RunArv(repo, "wait", "--timeout", "10");
        Assert.AreEqual(2, wait1.ExitCode, wait1.Stderr);
        StringAssert.Contains(Lf(wait1.Stdout), "  t1,blocking,a.txt,2,open,Why upper case?\n");
        Assert.AreEqual(Lf(RunArv(repo, "show").Stdout), Lf(wait1.Stdout));

        var reply = RunArv(repo, "reply", "t1", "-m", "Reverted, it was a typo", "--fixed");
        Assert.AreEqual(0, reply.ExitCode, reply.Stderr);
        StringAssert.Contains(Lf(reply.Stdout), "status: resolved\nopen: 0\n");

        repo.WriteFile("a.txt", "one\ntwo\n");
        var submit2 = RunArv(repo, "submit", "-m", "second");
        Assert.AreEqual(0, submit2.ExitCode, submit2.Stderr);
        StringAssert.StartsWith(Lf(submit2.Stdout), "review: r_1\nround: 2\n");

        var pending = RunArv(repo, "wait", "--timeout", "0");
        Assert.AreEqual(3, pending.ExitCode, pending.Stderr);

        using (var s = new OpenedService(repo))
        {
            s.Service.SetVerdict(new ReviewId(1), 2, Verdict.Approved, null);
        }

        var wait2 = RunArv(repo, "wait", "--timeout", "10");
        Assert.AreEqual(0, wait2.ExitCode, wait2.Stderr);
        Assert.AreEqual(
            "review: r_1\nround: 2\nverdict: approved\nsummary: second\nthreads: []\nnext: Approved. Commit without changing files.\n",
            Lf(wait2.Stdout));
    }
}
