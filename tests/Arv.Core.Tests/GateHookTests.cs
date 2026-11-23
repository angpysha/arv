using Arv.Core.Gate;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>
/// T008: <see cref="GateHook"/> on real git repositories (FR-010, FR-020…FR-025, plan.md "Ключові
/// рішення" 1): fast path, the action's directory, aliases, project scope and protected files.
/// </summary>
[TestClass]
public sealed class GateHookTests
{
    private const string Commit = "git commit -m x";

    private static GateDecision Command(GateRepo repo, string text, string? cwd = null, string? project = null) =>
        GateHook.EvaluateCommand(repo.Git, project ?? repo.Repo.Root, cwd ?? repo.Repo.Root, text, LexMode.Posix);

    private static GateDecision PathDecision(GateRepo repo, string path, string? project = null) =>
        GateHook.EvaluatePath(repo.Git, project ?? repo.Repo.Root, repo.Repo.Root, path);

    /// <summary>A git runner that cannot find git: any git call would throw.</summary>
    private static Git NoGit(GateRepo repo)
    {
        var empty = Path.Combine(repo.Temp.BaseDirectory, "no git here");
        Directory.CreateDirectory(empty);
        return new Git(searchPath: empty);
    }

    /// <summary>Approves the work tree and stages it, so a plain <c>git commit</c> commits exactly the approved state.</summary>
    private static void ApproveAndStage(GateRepo repo)
    {
        GateTestKit.SubmitAndApprove(repo);
        repo.Temp.RunGit("add", "-A");
    }

    /// <summary>The hook chain reports an open gate as <see cref="GateDecision.Pass"/> (allow prints nothing).</summary>
    private static void AssertOpen(GateDecision decision)
    {
        Assert.IsTrue(decision.IsOpen, decision.Reason);
        Assert.IsNull(decision.Reason);
    }

    private static void AssertProtected(GateDecision decision)
    {
        Assert.IsFalse(decision.IsOpen, "expected a closed gate");
        StringAssert.StartsWith(decision.Reason, "arv protects agent hook configuration (", StringComparison.Ordinal);
        Assert.AreEqual(GateReasons.NextAskHuman, decision.Next);
    }

    // ---- fast path (FR-010) ----------------------------------------------------------------

    [TestMethod]
    public void FastPath_NoGatedAction_PassesWithoutGitAndCreatesNoArv()
    {
        using var repo = new GateRepo();
        var git = NoGit(repo);
        Assert.ThrowsExactly<ArvException>(() => _ = git.ExecutablePath); // Proves the runner has no git.

        var decision = GateHook.EvaluateCommand(git, repo.Repo.Root, repo.Repo.Root, "ls -la", LexMode.Posix);

        Assert.AreSame(GateDecision.Pass, decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void FastPath_OrdinaryEditedFile_PassesWithoutGit()
    {
        using var repo = new GateRepo();

        var decision = GateHook.EvaluatePath(NoGit(repo), repo.Repo.Root, repo.Repo.Root, "src/a.cs");

        Assert.AreSame(GateDecision.Pass, decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    // ---- the action's directory (FR-021) ---------------------------------------------------

    [TestMethod]
    public void CdThenGitDashC_Approved_IsOpen()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("sub/b.txt", "b\n");
        ApproveAndStage(repo);

        var decision = Command(repo, "cd sub && git -C .. commit -m x");

        AssertOpen(decision);
    }

    [TestMethod]
    public void CdThenGitDashC_Unapproved_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("sub/b.txt", "b\n");

        var decision = Command(repo, "cd sub && git -C .. commit -m x");

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void CdIntoMissingDirectory_IsClosedUnresolvedDirectory()
    {
        using var repo = new GateRepo();

        var decision = Command(repo, "cd no-such-dir && git commit -m x");

        Assert.IsFalse(decision.IsOpen);
        StringAssert.StartsWith(decision.Reason, "cannot resolve the directory '", StringComparison.Ordinal);
        StringAssert.Contains(decision.Reason, "no-such-dir", StringComparison.Ordinal);
        Assert.AreEqual(GateReasons.NextRepoDir, decision.Next);
    }

    [TestMethod]
    public void CommitOutsideGit_Passes()
    {
        using var repo = new GateRepo();
        var plain = Path.Combine(repo.Temp.BaseDirectory, "plain dir");
        Directory.CreateDirectory(plain);

        Assert.AreSame(GateDecision.Pass, Command(repo, Commit, cwd: plain));
    }

    // ---- aliases ---------------------------------------------------------------------------

    [TestMethod]
    public void AliasForCommit_Unapproved_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.RunGit("config", "alias.ci", "commit");

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), Command(repo, "git ci -m x"));
    }

    [TestMethod]
    public void AliasForCommit_ApprovedAndStaged_IsOpen()
    {
        using var repo = new GateRepo();
        repo.Temp.RunGit("config", "alias.ci", "commit");
        ApproveAndStage(repo);

        AssertOpen(Command(repo, "git ci -m x"));
    }

    // ---- project scope (FR-022, R-SCOPE-1) -------------------------------------------------

    [TestMethod]
    public void LinkedWorktreeOfProject_IsGated()
    {
        using var repo = new GateRepo();
        var worktree = Path.Combine(repo.Temp.BaseDirectory, "linked wt");
        repo.Temp.RunGit("worktree", "add", "--quiet", "-b", "wt-branch", worktree);

        var decision = Command(repo, Commit, cwd: worktree);

        GateTestKit.AssertSame(GateReasons.NoReview("wt-branch"), decision);
    }

    [TestMethod]
    public void ForeignRepository_Passes()
    {
        using var repo = new GateRepo();
        using var foreign = new TempGitRepo(withInitialCommit: true);

        Assert.AreSame(GateDecision.Pass, Command(repo, Commit, cwd: foreign.Root));
        Assert.AreSame(GateDecision.Pass, Command(repo, "git -C '" + foreign.Root + "' commit -m x"));
        Assert.IsFalse(Directory.Exists(foreign.PathOf(".arv")));
    }

    [TestMethod]
    public void ProjectDirectoryOutsideGit_Passes()
    {
        using var repo = new GateRepo();
        var plain = Path.Combine(repo.Temp.BaseDirectory, "plain project");
        Directory.CreateDirectory(plain);

        Assert.AreSame(GateDecision.Pass, Command(repo, Commit, project: plain));
    }

    // ---- protected files (FR-024, FR-025) --------------------------------------------------

    [TestMethod]
    [DataRow(".claude/settings.json")]
    [DataRow(".claude/settings.local.json")]
    [DataRow(".github/hooks/arv.json")]
    public void EditProtectedFile_IsClosed(string relative)
    {
        using var repo = new GateRepo();

        var decision = PathDecision(repo, relative.Replace('/', Path.DirectorySeparatorChar));

        GateTestKit.AssertSame(GateReasons.Protected(relative), decision);
    }

    [TestMethod]
    public void EditProtectedFile_AbsolutePath_IsClosed()
    {
        using var repo = new GateRepo();

        AssertProtected(PathDecision(repo, repo.Temp.PathOf(".claude/settings.json")));
    }

    [TestMethod]
    public void EditGitPrePushHook_IsClosed()
    {
        using var repo = new GateRepo();

        AssertProtected(PathDecision(repo, Path.Combine(".git", "hooks", "pre-push")));
    }

    [TestMethod]
    public void EditOrdinaryFile_Passes()
    {
        using var repo = new GateRepo();

        Assert.AreSame(GateDecision.Pass, PathDecision(repo, Path.Combine("src", "a.cs")));
    }

    [TestMethod]
    public void EditProtectedFileOfForeignRepository_Passes()
    {
        using var repo = new GateRepo();
        using var foreign = new TempGitRepo(withInitialCommit: true);

        var decision = GateHook.EvaluatePath(repo.Git, repo.Repo.Root, foreign.Root, Path.Combine(".claude", "settings.json"));

        Assert.AreSame(GateDecision.Pass, decision);
    }

    [TestMethod]
    public void ShellWriteToProtectedFile_IsClosed()
    {
        using var repo = new GateRepo();

        AssertProtected(Command(repo, "echo '{\"disableAllHooks\":true}' > .claude/settings.local.json"));
    }

    [TestMethod]
    public void ShellReadOfProtectedFile_Passes()
    {
        using var repo = new GateRepo();

        Assert.AreSame(GateDecision.Pass, Command(repo, "cat .claude/settings.json"));
    }
}
