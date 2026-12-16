using Arv.Core.Gate;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><see cref="GateEvaluator"/> for <c>git push</c> and <c>gh pr create</c> (FR-015…FR-017, FR-023).</summary>
[TestClass]
public sealed class GateEvaluatorPushTests
{
    // ---- push: simple forms after committing the approved state (FR-015) --------------------

    [TestMethod]
    [DataRow(null, null)]
    [DataRow("origin", null)]
    [DataRow("origin", "HEAD")]
    [DataRow("origin", "feature")]
    [DataRow("origin", "refs/heads/feature")]
    [DataRow("origin", "HEAD:main")]
    [DataRow("origin", "feature:main")]
    [DataRow("origin", "+feature")]
    [DataRow("origin", "+HEAD:main")]
    [DataRow("https://example.invalid/x.git", "feature")]
    public void Push_SimpleFormAfterCommittingApprovedStateWithArvGitignore_IsOpen(string? remote, string? refspec)
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        Assert.AreNotEqual(
            string.Empty,
            repo.Temp.RunGit("ls-tree", "--name-only", "HEAD", "--", ".arv/.gitignore").Trim(),
            "the approved commit should contain .arv/.gitignore");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, remote, refspec));

        GateTestKit.AssertOpen(decision, repo);
    }

    [TestMethod]
    [DataRow("other:main")]
    [DataRow("other")]
    [DataRow(":main")]
    [DataRow("HEAD:")]
    [DataRow("refs/heads/other")]
    [DataRow("main:feature")]
    [DataRow("HEAD:a:b")]
    public void Push_RefspecOfAnotherSource_IsPushForm(string refspec)
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", refspec));

        GateTestKit.AssertSame(GateReasons.PushForm(refspec), decision);
    }

    [TestMethod]
    public void Push_ShaRefspec_IsPushForm()
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        var sha = repo.Temp.RunGit("rev-parse", "HEAD").Trim();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", sha));

        GateTestKit.AssertSame(GateReasons.PushForm(sha), decision);
    }

    [TestMethod]
    [DataRow("--tags")]
    [DataRow("--all")]
    [DataRow("--delete")]
    [DataRow("--mirror")]
    public void Push_DisallowedToken_IsPushFormEvenWhenApproved(string token)
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", null, disallowed: token));

        GateTestKit.AssertSame(GateReasons.PushForm(token), decision);
    }

    [TestMethod]
    public void Push_DryRun_PassesWithoutReview()
    {
        using var repo = new GateRepo();

        Assert.AreEqual(GateDecision.Pass, GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, dryRun: true)));
    }

    // ---- push: approval and HEAD tree --------------------------------------------------------

    [TestMethod]
    public void Push_NoReview_IsClosedAndCreatesNoArv()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.RunGit("add", "-A");
        repo.Temp.RunGit("commit", "--quiet", "-m", "unreviewed");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo));

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void Push_Pending_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Temp.Commit("pending");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo));

        GateTestKit.AssertSame(GateReasons.Pending(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Push_ApprovedButNotCommitted_IsOpen()
    {
        // HEAD is still the base: it carries nothing unapproved.
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo)), repo);
    }

    [TestMethod]
    public void Push_AfterPartialCommit_IsOpen() // partial approval
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.RunGit("add", "a.txt");
        repo.Temp.RunGit("commit", "--quiet", "-m", "part one");

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", "HEAD")), repo);
    }

    [TestMethod]
    public void Push_PartialCommitWithUnapprovedContent_IsHeadMismatch()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.WriteFile("a.txt", "EVIL\n");
        repo.Temp.RunGit("add", "a.txt");
        repo.Temp.RunGit("commit", "--quiet", "-m", "not what was approved");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", "HEAD"));

        GateTestKit.AssertSame(GateReasons.HeadMismatch(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Push_CommitBeyondApprovedState_IsHeadMismatch()
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        repo.Temp.WriteFile("b.txt", "not reviewed\n");
        repo.Temp.Commit("extra");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", "HEAD"));

        GateTestKit.AssertSame(GateReasons.HeadMismatch(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Push_DetachedHead_IsClosed()
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        repo.Temp.RunGit("switch", "--quiet", "--detach");

        GateTestKit.AssertSame(GateReasons.Detached(), GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo, "origin", "HEAD")));
    }

    [TestMethod]
    public void Push_RepositoryWithoutCommits_IsClosed()
    {
        using var temp = new TempGitRepo();
        var git = new Git(environment: temp.GitEnvironment);
        var info = RepoLocator.Locate(temp.Root, git);

        var decision = GateEvaluator.Evaluate(info, git, new PushAction(info.Root, null, null, false, null));

        GateTestKit.AssertSame(GateReasons.NoCommits(), decision);
    }

    [TestMethod]
    public void Push_CorruptDatabase_IsFailedWithoutException()
    {
        using var repo = new GateRepo();
        GateTestKit.CorruptDatabase(repo);

        GateTestKit.AssertFailed(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Push(repo)));
    }

    // ---- pull request (FR-017) --------------------------------------------------------------

    [TestMethod]
    public void PullRequest_NoUpstream_IsNotPushed()
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo));

        GateTestKit.AssertSame(GateReasons.NotPushed(), decision);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("feature")]
    [DataRow("someone:feature")]
    public void PullRequest_PushedWithUpstream_IsOpen(string? head)
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.RunGit("push", "--quiet", "-u", "origin", "feature");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo, head));

        GateTestKit.AssertOpen(decision, repo);
    }

    [TestMethod]
    public void PullRequest_HeadAheadOfUpstreamWithSameTree_IsNotPushed()
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.RunGit("push", "--quiet", "-u", "origin", "feature");
        repo.Temp.RunGit("commit", "--quiet", "--allow-empty", "-m", "empty");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo));

        GateTestKit.AssertSame(GateReasons.NotPushed(), decision);
    }

    [TestMethod]
    public void PullRequest_HeadDiffersFromApproval_IsHeadMismatch()
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        repo.Temp.WriteFile("b.txt", "not reviewed\n");
        repo.Temp.Commit("extra");
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.RunGit("push", "--quiet", "-u", "origin", "feature");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo));

        GateTestKit.AssertSame(GateReasons.HeadMismatch(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    [DataRow("other")]
    [DataRow("someone:other")]
    [DataRow("a:b:feature")]
    public void PullRequest_ForeignHead_IsClosed(string head)
    {
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo, head));

        GateTestKit.AssertSame(GateReasons.ForeignHead(head), decision);
    }

    [TestMethod]
    public void PullRequest_NoReview_IsClosed()
    {
        using var repo = new GateRepo();

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo)));
    }

    [TestMethod]
    public void PullRequest_DryRun_PassesWithoutReview()
    {
        using var repo = new GateRepo();

        Assert.AreEqual(GateDecision.Pass, GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo, dryRun: true)));
    }

    [TestMethod]
    public void PullRequest_DetachedHead_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.RunGit("switch", "--quiet", "--detach");

        GateTestKit.AssertSame(GateReasons.Detached(), GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo)));
    }

    [TestMethod]
    public void PullRequest_CorruptDatabase_IsFailedWithoutException()
    {
        using var repo = new GateRepo();
        GateTestKit.CorruptDatabase(repo);

        GateTestKit.AssertFailed(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.PullRequest(repo)));
    }
}
