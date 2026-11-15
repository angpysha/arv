using Arv.Core;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class RepoLocatorTests
{
    private static readonly Git Git = new();

    [TestMethod]
    public void FromNestedSubdirectory_ReturnsRoot()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var dir = repo.CreateDirectory("a/b");

        var info = RepoLocator.Locate(dir, Git);

        Assert.AreEqual(repo.Root, info.Root);
        Assert.AreEqual(Path.Combine(repo.Root, ".git"), info.GitDir);
        Assert.IsTrue(Path.IsPathFullyQualified(info.Root));
        Assert.IsTrue(Path.IsPathFullyQualified(info.GitDir));
    }

    [TestMethod]
    public void FromRoot_ReturnsRoot()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        Assert.AreEqual(repo.Root, RepoLocator.Locate(repo.Root, Git).Root);
    }

    [TestMethod]
    public void FromGitDirectory_ReturnsRoot()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);

        Assert.AreEqual(repo.Root, RepoLocator.Locate(Path.Combine(repo.Root, ".git"), Git).Root);
        Assert.AreEqual(repo.Root, RepoLocator.Locate(Path.Combine(repo.Root, ".git", "objects"), Git).Root);
    }

    [TestMethod]
    public void FromArvDirectory_ReturnsRoot()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var arv = repo.CreateDirectory(".arv");

        Assert.AreEqual(repo.Root, RepoLocator.Locate(arv, Git).Root);
    }

    [TestMethod]
    public void ThroughSymlink_ReturnsRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Directory symlinks need extra privileges on Windows.");
        }

        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.CreateDirectory("a");
        var link = Path.Combine(repo.BaseDirectory, "link");
        Directory.CreateSymbolicLink(link, repo.Root);

        Assert.AreEqual(repo.Root, RepoLocator.Locate(Path.Combine(link, "a"), Git).Root);
    }

    [TestMethod]
    public void InRepositoryWithoutCommits_ReturnsRoot()
    {
        using var repo = new TempGitRepo();
        var dir = repo.CreateDirectory("sub");

        Assert.AreEqual(repo.Root, RepoLocator.Locate(dir, Git).Root);
    }

    [TestMethod]
    public void InLinkedWorktree_ReturnsWorktreeRoot()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var worktree = Path.Combine(repo.BaseDirectory, "wt");
        repo.RunGit("worktree", "add", "--quiet", "-b", "feature", worktree);
        var sub = Path.Combine(worktree, "x");
        Directory.CreateDirectory(sub);

        var info = RepoLocator.Locate(sub, Git);

        Assert.AreEqual(worktree, info.Root);
        Assert.AreEqual(Path.Combine(repo.Root, ".git", "worktrees", "wt"), info.GitDir);
    }

    [TestMethod]
    public void OutsideRepository_Throws()
    {
        using var repo = new TempGitRepo();
        var outside = Path.Combine(repo.BaseDirectory, "outside");
        Directory.CreateDirectory(outside);

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoLocator.Locate(outside, Git));
        Assert.AreEqual("not inside a git work tree.", ex.Message);
    }

    [TestMethod]
    public void MissingWorkingDirectory_Throws()
    {
        using var repo = new TempGitRepo();

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoLocator.Locate(Path.Combine(repo.BaseDirectory, "missing"), Git));
        Assert.AreEqual("not inside a git work tree.", ex.Message);
    }

    [TestMethod]
    public void InBareRepository_Throws()
    {
        using var repo = new TempGitRepo();
        repo.RunGitIn(repo.BaseDirectory, "init", "--bare", "--quiet", "bare.git");
        var bare = Path.Combine(repo.BaseDirectory, "bare.git");

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoLocator.Locate(bare, Git));
        Assert.AreEqual("bare repositories are not supported.", ex.Message);

        ex = Assert.ThrowsExactly<ArvException>(() => RepoLocator.Locate(Path.Combine(bare, "objects"), Git));
        Assert.AreEqual("bare repositories are not supported.", ex.Message);
    }
}
