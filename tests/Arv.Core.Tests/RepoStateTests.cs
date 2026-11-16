using Arv.Core.Repo;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class RepoStateTests
{
    private static (RepoInfo Info, Git Git) Locate(TempGitRepo repo)
    {
        var git = new Git(environment: repo.GitEnvironment);
        return (RepoLocator.Locate(repo.Root, git), git);
    }

    [TestMethod]
    public void GetHead_NoCommits_Throws()
    {
        using var repo = new TempGitRepo();
        var (info, git) = Locate(repo);

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoState.GetHead(info, git));

        Assert.AreEqual("repository has no commits; create an initial commit first.", ex.Message);
    }

    [TestMethod]
    public void GetHead_Detached_Throws()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.RunGit("switch", "--quiet", "--detach", "HEAD");
        var (info, git) = Locate(repo);

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoState.GetHead(info, git));

        Assert.AreEqual("HEAD is detached; switch to a branch first.", ex.Message);
    }

    [TestMethod]
    public void GetHead_OnBranch_ReturnsShortNameAndSha()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature/x");
        var sha = repo.Commit("work");
        var (info, git) = Locate(repo);

        var head = RepoState.GetHead(info, git);

        Assert.AreEqual(new HeadState("feature/x", sha), head);
    }

    [TestMethod]
    public void ResolveTarget_LocalBranch_WinsOverRemote()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var first = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.RunGit("update-ref", "refs/remotes/origin/main", first);
        var second = repo.Commit("second");
        var (info, git) = Locate(repo);

        var target = RepoState.ResolveTarget(info, git, "main");

        Assert.AreEqual(new ResolvedTarget("main", "refs/heads/main", second), target);
    }

    [TestMethod]
    public void ResolveTarget_OnlyRemote_UsesOriginRef()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var sha = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.RunGit("update-ref", "refs/remotes/origin/main", sha);
        repo.SwitchNewBranch("feat");
        repo.RunGit("branch", "-D", "main");
        var (info, git) = Locate(repo);

        var target = RepoState.ResolveTarget(info, git, "main");

        Assert.AreEqual(new ResolvedTarget("main", "refs/remotes/origin/main", sha), target);
    }

    [TestMethod]
    public void ResolveTarget_TagWithSameName_DoesNotWin()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var tagged = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.RunGit("tag", "main", tagged);
        var branchSha = repo.Commit("second");
        var (info, git) = Locate(repo);

        Assert.AreEqual(branchSha, RepoState.ResolveTarget(info, git, "main").Sha);

        // A tag alone is not a target either.
        repo.RunGit("tag", "release", tagged);
        Assert.ThrowsExactly<ArvException>(() => RepoState.ResolveTarget(info, git, "release"));
    }

    [TestMethod]
    [DataRow("develop")]
    [DataRow("main~1")]
    [DataRow("")]
    public void ResolveTarget_Missing_Throws(string name)
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.Commit("second");
        var (info, git) = Locate(repo);

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoState.ResolveTarget(info, git, name));

        Assert.AreEqual(
            $"target branch '{name}' not found (looked for refs/heads/{name} and refs/remotes/origin/{name}); pass --target.",
            ex.Message);
    }

    [TestMethod]
    public void MergeBase_ReturnsForkPoint()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var fork = repo.RunGit("rev-parse", "HEAD").Trim();
        repo.Commit("on main");
        repo.SwitchNewBranch("feat");
        repo.RunGit("reset", "--quiet", "--hard", fork);
        repo.Commit("on feat");
        var (info, git) = Locate(repo);

        Assert.AreEqual(fork, RepoState.MergeBase(info, git, "HEAD", "refs/heads/main"));
    }

    [TestMethod]
    public void MergeBase_BranchEqualsTarget_IsHead()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var head = repo.Commit("second");
        var (info, git) = Locate(repo);
        var target = RepoState.ResolveTarget(info, git, "main");

        Assert.AreEqual(head, RepoState.MergeBase(info, git, "HEAD", target.RefName));
    }

    [TestMethod]
    public void MergeBase_UnrelatedHistories_Throws()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.RunGit("switch", "--quiet", "--orphan", "lonely");
        repo.Commit("unrelated root");
        var (info, git) = Locate(repo);

        var ex = Assert.ThrowsExactly<ArvException>(
            () => RepoState.MergeBase(info, git, "refs/heads/lonely", "refs/heads/main"));

        Assert.AreEqual("branch 'lonely' has no common ancestor with 'main'.", ex.Message);
    }

    [TestMethod]
    public void MergeBase_RemoteTarget_MessageUsesTargetName()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.RunGit("update-ref", "refs/remotes/origin/main", repo.RunGit("rev-parse", "HEAD").Trim());
        repo.RunGit("switch", "--quiet", "--orphan", "lonely");
        repo.Commit("unrelated root");
        var (info, git) = Locate(repo);

        var ex = Assert.ThrowsExactly<ArvException>(
            () => RepoState.MergeBase(info, git, "lonely", "refs/remotes/origin/main"));

        Assert.AreEqual("branch 'lonely' has no common ancestor with 'main'.", ex.Message);
    }

    [TestMethod]
    public void MergeBase_UnknownRevision_ReportsGitFailure()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var (info, git) = Locate(repo);

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoState.MergeBase(info, git, "HEAD", "refs/heads/nope"));

        Assert.StartsWith("git merge-base failed", ex.Message);
    }
}
