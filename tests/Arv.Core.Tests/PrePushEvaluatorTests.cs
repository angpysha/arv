using Arv.Core.Gate;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><see cref="PrePushEvaluator"/> (FR-032, R-PUSH-1) against a bare remote.</summary>
[TestClass]
public sealed class PrePushEvaluatorTests
{
    private static readonly string Zero = new('0', 40);

    private static string Head(GateRepo repo) => repo.Temp.RunGit("rev-parse", "HEAD").Trim();

    private static string Line(string localRef, string localSha, string remoteRef, string? remoteSha = null) =>
        $"{localRef} {localSha} {remoteRef} {remoteSha ?? Zero}";

    private static IReadOnlyList<(string RemoteRef, GateDecision Decision)> Run(GateRepo repo, params string[] lines) =>
        PrePushEvaluator.Evaluate(repo.Repo, repo.Git, "origin", lines);

    private static GateRepo ApprovedWithOrigin()
    {
        var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        GateTestKit.AddBareOrigin(repo);
        return repo;
    }

    [TestMethod]
    public void ApprovedBranch_IsOpen()
    {
        using var repo = ApprovedWithOrigin();

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/feature"));

        Assert.HasCount(1, results);
        Assert.AreEqual("refs/heads/feature", results[0].RemoteRef);
        GateTestKit.AssertOpen(results[0].Decision, repo);
    }

    [TestMethod]
    public void UnapprovedBranch_IsClosed()
    {
        using var repo = new GateRepo();
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.Commit("unreviewed");

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/feature"));

        Assert.HasCount(1, results);
        GateTestKit.AssertSame(GateReasons.NoReview("feature"), results[0].Decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void ApprovedButCommitDiffers_IsHeadMismatch()
    {
        using var repo = ApprovedWithOrigin();
        repo.Temp.WriteFile("b.txt", "not reviewed\n");
        repo.Temp.Commit("extra");

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/feature"));

        GateTestKit.AssertSame(GateReasons.HeadMismatch(repo.Last!.Review, 1), results[0].Decision);
    }

    [TestMethod]
    public void PartialCommitOfApproval_IsOpen() // partial approval
    {
        using var repo = new GateRepo();
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.RunGit("add", "a.txt");
        repo.Temp.RunGit("commit", "--quiet", "-m", "part one");

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/feature"));

        GateTestKit.AssertOpen(results[0].Decision, repo);
    }

    [TestMethod]
    public void HeadLocalRef_UsesCurrentBranch()
    {
        using var repo = ApprovedWithOrigin();

        var results = Run(repo, Line("HEAD", Head(repo), "refs/heads/main"));

        Assert.HasCount(1, results);
        Assert.AreEqual("refs/heads/main", results[0].RemoteRef);
        GateTestKit.AssertOpen(results[0].Decision, repo);
    }

    [TestMethod]
    public void HeadLocalRefWhenDetached_IsClosed()
    {
        using var repo = ApprovedWithOrigin();
        repo.Temp.RunGit("switch", "--quiet", "--detach");

        var results = Run(repo, Line("HEAD", Head(repo), "refs/heads/main"));

        GateTestKit.AssertSame(GateReasons.Detached(), results[0].Decision);
    }

    [TestMethod]
    public void TagOnPublishedCommit_Passes()
    {
        using var repo = new GateRepo();
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.Commit("unreviewed but already published");
        repo.Temp.RunGit("push", "--quiet", "origin", "feature");
        repo.Temp.RunGit("tag", "v1");

        var results = Run(repo, Line("refs/tags/v1", Head(repo), "refs/tags/v1"));

        Assert.HasCount(1, results);
        Assert.AreEqual(GateDecision.Pass, results[0].Decision);
    }

    [TestMethod]
    public void TagOnUnpublishedApprovedBranchTip_UsesThatBranch()
    {
        using var repo = ApprovedWithOrigin();
        repo.Temp.RunGit("tag", "v1");

        var results = Run(repo, Line("refs/tags/v1", Head(repo), "refs/tags/v1"));

        GateTestKit.AssertOpen(results[0].Decision, repo);
    }

    [TestMethod]
    public void UnpublishedShaThatIsNoBranchTip_IsClosed()
    {
        using var repo = ApprovedWithOrigin();
        var approved = Head(repo);
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Temp.Commit("moves feature past the approved commit");

        var results = Run(repo, Line(approved, approved, "refs/heads/release"));

        GateTestKit.AssertSame(GateReasons.NoReview(approved), results[0].Decision);
    }

    [TestMethod]
    public void Delete_IsSkipped()
    {
        using var repo = ApprovedWithOrigin();

        var results = Run(repo, Line("(delete)", Zero, "refs/heads/old", Head(repo)));

        Assert.HasCount(0, results);
    }

    [TestMethod]
    public void BranchAlreadyOnRemote_Passes()
    {
        using var repo = new GateRepo();
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.RunGit("push", "--quiet", "origin", "feature");

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/copy"));

        Assert.AreEqual(GateDecision.Pass, results[0].Decision);
    }

    [TestMethod]
    public void TwoRefsOneUnapproved_OneIsClosed()
    {
        using var repo = ApprovedWithOrigin();
        var approved = Head(repo);
        repo.Temp.SwitchNewBranch("other");
        repo.Temp.WriteFile("o.txt", "o\n");
        var other = repo.Temp.Commit("unreviewed");
        repo.Temp.RunGit("switch", "--quiet", "feature");

        var results = Run(
            repo,
            Line("refs/heads/feature", approved, "refs/heads/feature"),
            Line("refs/heads/other", other, "refs/heads/other"));

        Assert.HasCount(2, results);
        GateTestKit.AssertOpen(results[0].Decision, repo);
        Assert.AreEqual("refs/heads/other", results[1].RemoteRef);
        GateTestKit.AssertSame(GateReasons.NoReview("other"), results[1].Decision);
    }

    [TestMethod]
    public void CrlfAndEmptyLines_AreHandled()
    {
        using var repo = ApprovedWithOrigin();

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/feature") + "\r", "\r", string.Empty);

        Assert.HasCount(1, results);
        Assert.AreEqual("refs/heads/feature", results[0].RemoteRef);
        GateTestKit.AssertOpen(results[0].Decision, repo);
    }

    [TestMethod]
    public void MalformedLines_AreFailedWithoutException()
    {
        using var repo = ApprovedWithOrigin();

        var results = Run(repo, "refs/heads/feature only-three-fields refs/heads/feature", Line("refs/heads/feature", "--all", "refs/heads/feature"));

        Assert.HasCount(2, results);
        GateTestKit.AssertFailed(results[0].Decision);
        GateTestKit.AssertFailed(results[1].Decision);
        Assert.AreEqual("refs/heads/feature", results[1].RemoteRef);
    }

    [TestMethod]
    public void CorruptDatabase_IsFailedWithoutException()
    {
        using var repo = new GateRepo();
        GateTestKit.AddBareOrigin(repo);
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.Commit("unreviewed");
        GateTestKit.CorruptDatabase(repo);

        var results = Run(repo, Line("refs/heads/feature", Head(repo), "refs/heads/feature"));

        Assert.HasCount(1, results);
        GateTestKit.AssertFailed(results[0].Decision);
    }
}
