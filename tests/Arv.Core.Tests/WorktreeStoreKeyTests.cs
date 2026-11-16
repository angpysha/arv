using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>
/// OQ-5: every worktree has its own <c>.arv/</c> database with its own review numbering, while
/// <c>refs/arv/</c> is shared by all worktrees of the repository. The store key keeps their
/// snapshot refs apart.
/// </summary>
[TestClass]
public sealed class WorktreeStoreKeyTests
{
    [TestMethod]
    public void SubmitInTwoWorktrees_BothGetR1_RefsDoNotCollide_CloseKeepsTheOther()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("main-side.txt", "main worktree\n");

        var linkedRoot = Path.Combine(repo.BaseDirectory, "linked");
        repo.RunGit("worktree", "add", "--quiet", "-b", "other", linkedRoot, "main");
        File.WriteAllText(Path.Combine(linkedRoot, "linked-side.txt"), "linked worktree\n");

        var mainInfo = RepoLocator.Locate(repo.Root, git);
        var linkedInfo = RepoLocator.Locate(linkedRoot, git);
        Assert.AreNotEqual(mainInfo.Root, linkedInfo.Root);

        using var mainStore = ArvStore.Open(mainInfo);
        using var linkedStore = ArvStore.Open(linkedInfo);
        Assert.AreNotEqual(mainStore.StoreKey, linkedStore.StoreKey);

        var mainService = new ReviewService(mainInfo, mainStore, git);
        var linkedService = new ReviewService(linkedInfo, linkedStore, git);
        var mainResult = mainService.Submit("main side", target: null);
        var linkedResult = linkedService.Submit("linked side", target: null);

        Assert.AreEqual(new ReviewId(1), mainResult.Review);
        Assert.AreEqual(new ReviewId(1), linkedResult.Review);

        var mainRef = $"refs/arv/{mainStore.StoreKey}/r_1/1";
        var linkedRef = $"refs/arv/{linkedStore.StoreKey}/r_1/1";
        CollectionAssert.AreEquivalent(new[] { mainRef, linkedRef }, ArvRefNames(repo));
        Assert.AreEqual(mainService.Get(new ReviewId(1)).Rounds[0].TreeHash, Tree(repo, mainRef));
        Assert.AreEqual(linkedService.Get(new ReviewId(1)).Rounds[0].TreeHash, Tree(repo, linkedRef));
        Assert.AreNotEqual(Tree(repo, mainRef), Tree(repo, linkedRef));

        linkedService.Close(new ReviewId(1));

        CollectionAssert.AreEqual(new[] { mainRef }, ArvRefNames(repo));
        Assert.AreEqual(ReviewStatus.Open, mainService.Get(new ReviewId(1)).Review.Status);
    }

    private static string[] ArvRefNames(TempGitRepo repo) =>
        repo.RunGit("for-each-ref", "--format=%(refname)", "refs/arv/")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static string Tree(TempGitRepo repo, string refName) =>
        repo.RunGit("rev-parse", refName + "^{tree}").Trim();
}
