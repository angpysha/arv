using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Snapshots;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class ArvRefsTests
{
    private const string Key = "0123456789ab";

    private static Git GitFor(TempGitRepo repo) => new(environment: repo.GitEnvironment);

    private static RepoInfo Locate(TempGitRepo repo) => RepoLocator.Locate(repo.Root, GitFor(repo));

    [TestMethod]
    public void RoundRef_UsesStoreKeyReviewAndRound()
    {
        Assert.AreEqual("refs/arv/0123456789ab/r_12/2", ArvRefs.RoundRef(Key, new ReviewId(12), 2));
        Assert.AreEqual("refs/arv/0123456789ab/r_12/", ArvRefs.ReviewPrefix(Key, new ReviewId(12)));
    }

    [TestMethod]
    public void Create_NewRef_PointsToSha_AndIsNotABranch()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var head = repo.RunGit("rev-parse", "HEAD").Trim();
        var name = ArvRefs.RoundRef(Key, new ReviewId(1), 1);

        Assert.IsTrue(ArvRefs.Create(Locate(repo), GitFor(repo), name, head));

        Assert.AreEqual(head, ArvRefs.TryRead(Locate(repo), GitFor(repo), name));
        Assert.DoesNotContain("arv", repo.RunGit("branch", "-a"));
    }

    [TestMethod]
    public void Create_ExistingRef_ReturnsFalse_AndKeepsValue()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var first = repo.RunGit("rev-parse", "HEAD").Trim();
        var second = repo.Commit("second");
        var name = ArvRefs.RoundRef(Key, new ReviewId(1), 1);
        ArvRefs.Create(Locate(repo), GitFor(repo), name, first);

        Assert.IsFalse(ArvRefs.Create(Locate(repo), GitFor(repo), name, second));
        Assert.AreEqual(first, ArvRefs.TryRead(Locate(repo), GitFor(repo), name));
    }

    [TestMethod]
    public void Replace_WithCorrectOld_Moves_WithWrongOld_Throws()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var first = repo.RunGit("rev-parse", "HEAD").Trim();
        var second = repo.Commit("second");
        var name = ArvRefs.RoundRef(Key, new ReviewId(1), 1);
        ArvRefs.Create(Locate(repo), GitFor(repo), name, first);

        Assert.ThrowsExactly<ArvException>(() => ArvRefs.Replace(Locate(repo), GitFor(repo), name, second, second));
        Assert.AreEqual(first, ArvRefs.TryRead(Locate(repo), GitFor(repo), name));

        ArvRefs.Replace(Locate(repo), GitFor(repo), name, second, first);
        Assert.AreEqual(second, ArvRefs.TryRead(Locate(repo), GitFor(repo), name));
    }

    [TestMethod]
    public void DeleteReview_RemovesOnlyThatReview()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var head = repo.RunGit("rev-parse", "HEAD").Trim();
        var info = Locate(repo);
        var git = GitFor(repo);
        ArvRefs.Create(info, git, ArvRefs.RoundRef(Key, new ReviewId(1), 1), head);
        ArvRefs.Create(info, git, ArvRefs.RoundRef(Key, new ReviewId(1), 2), head);
        ArvRefs.Create(info, git, ArvRefs.RoundRef(Key, new ReviewId(10), 1), head);
        ArvRefs.Create(info, git, ArvRefs.RoundRef("ffffffffffff", new ReviewId(1), 1), head);

        Assert.AreEqual(2, ArvRefs.DeleteReview(info, git, ArvRefs.ReviewPrefix(Key, new ReviewId(1))));

        var left = repo.RunGit("for-each-ref", "--format=%(refname)", "refs/arv/")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        CollectionAssert.AreEquivalent(
            new[] { "refs/arv/0123456789ab/r_10/1", "refs/arv/ffffffffffff/r_1/1" },
            left);
    }

    [TestMethod]
    public void DeleteReview_NothingToDelete_ReturnsZero()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        Assert.AreEqual(0, ArvRefs.DeleteReview(Locate(repo), GitFor(repo), ArvRefs.ReviewPrefix(Key, new ReviewId(3))));
    }

    [TestMethod]
    public void Delete_MissingRef_IsNotAnError()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var head = repo.RunGit("rev-parse", "HEAD").Trim();
        var name = ArvRefs.RoundRef(Key, new ReviewId(1), 1);
        ArvRefs.Create(Locate(repo), GitFor(repo), name, head);

        ArvRefs.Delete(Locate(repo), GitFor(repo), name);
        ArvRefs.Delete(Locate(repo), GitFor(repo), name);

        Assert.IsNull(ArvRefs.TryRead(Locate(repo), GitFor(repo), name));
    }
}
