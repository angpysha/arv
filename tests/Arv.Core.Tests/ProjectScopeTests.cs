using Arv.Core.Gate;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><see cref="ProjectScope"/> (R-SCOPE-1, FR-022, FR-023).</summary>
[TestClass]
public sealed class ProjectScopeTests
{
    [TestMethod]
    public void SameRootAndSubdirectory_AreSameProject()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);
        var sub = repo.CreateDirectory("src/deep");

        Assert.IsTrue(ProjectScope.IsSameProject(git, repo.Root, repo.Root));
        Assert.IsTrue(ProjectScope.IsSameProject(git, repo.Root, sub));
        Assert.IsTrue(ProjectScope.IsSameProject(git, sub, repo.Root));
    }

    [TestMethod]
    public void LinkedWorktree_IsSameProject()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);
        var worktree = Path.Combine(repo.BaseDirectory, "wt with spaces");
        repo.RunGit("worktree", "add", "--quiet", "-b", "other", worktree);

        Assert.IsTrue(ProjectScope.IsSameProject(git, repo.Root, worktree));
        Assert.IsTrue(ProjectScope.IsSameProject(git, worktree, repo.Root));

        var located = ProjectScope.TryLocate(git, worktree);
        Assert.IsNotNull(located);
        Assert.AreEqual(ProjectScope.CommonGitDir(git, RepoLocator.Locate(repo.Root, git)), ProjectScope.CommonGitDir(git, located));
    }

    [TestMethod]
    public void UnrelatedRepository_IsNotSameProject()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using var other = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);

        Assert.IsFalse(ProjectScope.IsSameProject(git, repo.Root, other.Root));
    }

    [TestMethod]
    public void DirectoryOutsideGit_IsNotSameProject()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);
        var outside = Path.Combine(repo.BaseDirectory, "plain dir");
        Directory.CreateDirectory(outside);

        Assert.IsNull(ProjectScope.TryLocate(git, outside));
        Assert.IsFalse(ProjectScope.IsSameProject(git, repo.Root, outside));
        Assert.IsFalse(ProjectScope.IsSameProject(git, outside, repo.Root));
        Assert.IsFalse(ProjectScope.IsSameProject(git, repo.Root, Path.Combine(repo.BaseDirectory, "missing")));
    }

    [TestMethod]
    public void MissingGit_IsAnErrorNotOutsideGit()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var noGit = new Git(searchPath: Path.Combine(repo.BaseDirectory, "empty-path"));

        Assert.ThrowsExactly<ArvException>(() => ProjectScope.TryLocate(noGit, repo.Root));
        Assert.ThrowsExactly<ArvException>(() => ProjectScope.IsSameProject(noGit, repo.Root, repo.Root));
    }

    [TestMethod]
    public void CommonGitDir_IsNativeAbsoluteWithoutTrailingSeparator()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);
        var sub = repo.CreateDirectory("dir with spaces");

        var common = ProjectScope.CommonGitDir(git, RepoLocator.Locate(sub, git));

        Assert.AreEqual(Path.Combine(repo.Root, ".git"), common);
        Assert.IsTrue(ProjectScope.IsSameProject(git, sub, repo.Root));
    }

    [TestMethod]
    public void NonCanonicalProjectPath_IsSameProject()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);

        // On macOS the temp path goes through the /var → /private/var symlink, as a
        // CLAUDE_PROJECT_DIR may; elsewhere it is simply another spelling of the root.
        var nonCanonical = Path.Combine(Path.GetTempPath(), "arv-tests", Path.GetFileName(repo.BaseDirectory), "repo");
        Assert.IsTrue(Directory.Exists(nonCanonical));

        Assert.IsTrue(ProjectScope.IsSameProject(git, nonCanonical, repo.Root));
    }

    [TestMethod]
    public void DifferentCase_IsSameProjectOnCaseInsensitivePlatforms()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            Assert.Inconclusive("case-insensitive comparison applies on Windows and macOS only");
        }

        using var repo = new TempGitRepo(withInitialCommit: true);
        var git = new Git(environment: repo.GitEnvironment);
        var upper = Path.Combine(repo.BaseDirectory, "REPO");
        if (!Directory.Exists(upper))
        {
            Assert.Inconclusive("the temp file system is case-sensitive");
        }

        Assert.IsTrue(ProjectScope.IsSameProject(git, upper, repo.Root));
    }
}
