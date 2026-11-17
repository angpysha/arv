using Arv.Core.Gate;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><see cref="ApprovalLookup"/> (plan «Ключові рішення» 4, FR-001…FR-003).</summary>
[TestClass]
public sealed class ApprovalLookupTests
{
    [TestMethod]
    public void NoArvDirectory_ReturnsNullAndCreatesNothing()
    {
        using var repo = new GateRepo();

        Assert.IsNull(ApprovalLookup.Find(repo.Repo, repo.Git, "feature"));
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void ArvDirectoryWithoutDatabase_ReturnsNullAndCreatesNoDatabase()
    {
        using var repo = new GateRepo();
        repo.Temp.CreateDirectory(".arv");

        Assert.IsNull(ApprovalLookup.Find(repo.Repo, repo.Git, "feature"));
        CollectionAssert.AreEqual(Array.Empty<string>(), Directory.GetFileSystemEntries(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void NoReviewForBranch_ReturnsNull()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();

        Assert.IsNull(ApprovalLookup.Find(repo.Repo, repo.Git, "other"));
    }

    [TestMethod]
    public void PendingRound_ReturnsOpenPendingState()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        var submitted = repo.Submit();

        var state = ApprovalLookup.Find(repo.Repo, repo.Git, "feature");

        Assert.IsNotNull(state);
        Assert.AreEqual(submitted.Review, state.Review);
        Assert.AreEqual(1, state.Round);
        Assert.AreEqual(repo.LatestTree(), state.Tree);
        Assert.AreEqual(ReviewStatus.Open, state.Status);
        Assert.AreEqual(Verdict.Pending, state.Verdict);
        Assert.AreEqual("feature", state.Branch);
    }

    [TestMethod]
    public void ApprovedRound_ReturnsApprovedState()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Temp.WriteFile("a.txt", "a second round\n");
        repo.Submit();
        repo.Approve();

        var state = ApprovalLookup.Find(repo.Repo, repo.Git, "feature");

        Assert.IsNotNull(state);
        Assert.AreEqual(2, state.Round);
        Assert.AreEqual(repo.LatestTree(), state.Tree);
        Assert.AreEqual(ReviewStatus.Approved, state.Status);
        Assert.AreEqual(Verdict.Approved, state.Verdict);
    }

    [TestMethod]
    public void ChangesRequested_ReturnsOpenState()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.RequestChanges();

        var state = ApprovalLookup.Find(repo.Repo, repo.Git, "feature");

        Assert.IsNotNull(state);
        Assert.AreEqual(ReviewStatus.Open, state.Status);
        Assert.AreEqual(Verdict.ChangesRequested, state.Verdict);
    }

    [TestMethod]
    public void NewRoundAfterApproval_ReturnsLatestPendingRound()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.WriteFile("a.txt", "a changed after approval\n");
        repo.Submit();

        var state = ApprovalLookup.Find(repo.Repo, repo.Git, "feature");

        Assert.IsNotNull(state);
        Assert.AreEqual(2, state.Round);
        Assert.AreEqual(Verdict.Pending, state.Verdict);
    }

    [TestMethod]
    public void CorruptDatabase_Throws()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile(".arv/arv.db", "this is not a sqlite database, just some garbage bytes to fill a page\n");

        Assert.ThrowsExactly<ArvException>(() => ApprovalLookup.Find(repo.Repo, repo.Git, "feature"));
    }
}
