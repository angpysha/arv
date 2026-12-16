using Arv.Cli.Tests.TestSupport;
using Arv.Core;
using Arv.Core.Gate;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T013 / US4: the <c>pre-push</c> hook installed by <c>arv init --git-hook</c>, run by a real
/// <c>git push</c> to a bare remote whose path contains a space. The installed script is
/// <c>#!/bin/sh … exec arv gate --pre-push "$@"</c>, so the push runs with <c>PATH</c> = the apphost
/// directory + the inherited <c>PATH</c>. Every child pins the git config and clears the git/project
/// variables it could inherit (this suite may itself run inside an agent session). Needs <c>sh</c>, so
/// it is inconclusive on Windows.
/// </summary>
[TestClass]
public sealed class PrePushHookTests
{
    private static string GitExecutable => new Git().ExecutablePath;

    private static void RequireShell()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The pre-push hook is a sh script; git on Windows runs it through its own sh, which this suite does not verify.");
        }
    }

    private static Dictionary<string, string?> ChildEnv(TempGitRepo temp)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = temp.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
            ["CLAUDE_PROJECT_DIR"] = null,
            ["COPILOT_PROJECT_DIR"] = null,
            ["PATH"] = string.IsNullOrEmpty(path) ? AppContext.BaseDirectory : AppContext.BaseDirectory + Path.PathSeparator + path,
        };
    }

    private static ProcessResult Arv(TempGitRepo temp, string workingDir, params string[] args) =>
        ArvProcess.RunExecutable(ArvProcess.ApphostPath, workingDir, args, ChildEnv(temp), ArvProcess.DefaultTimeout);

    private static ProcessResult Push(TempGitRepo temp, string workingDir, params string[] args) =>
        ArvProcess.RunExecutable(GitExecutable, workingDir, ["push", .. args], ChildEnv(temp), ArvProcess.DefaultTimeout);

    /// <summary>A <see cref="GateRepo"/> with a bare remote <c>origin</c> (path with a space) and the arv hooks installed.</summary>
    private static (GateRepo Repo, string Remote) Setup()
    {
        var repo = new GateRepo();
        var remote = Path.Combine(repo.Temp.BaseDirectory, "remote with space.git");
        repo.Temp.RunGitIn(repo.Temp.BaseDirectory, "init", "--quiet", "--bare", remote);
        repo.Temp.RunGit("remote", "add", "origin", remote);

        var init = Arv(repo.Temp, repo.Repo.Root, "init", "--git-hook");
        Assert.AreEqual(0, init.ExitCode, init.Stdout + init.Stderr);
        Assert.IsTrue(File.Exists(repo.Temp.PathOf(".git/hooks/pre-push")), "init --git-hook must install the pre-push hook");
        return (repo, remote);
    }

    private static string RemoteRef(GateRepo repo, string remote, string branch)
    {
        var result = repo.Git.Run(remote, "rev-parse", "--verify", "-q", "refs/heads/" + branch);
        return result.Success ? result.Stdout.Trim() : string.Empty;
    }

    /// <summary>Submits the work tree of <paramref name="workTree"/> with the apphost and approves the round in-process.</summary>
    private static void SubmitAndApprove(GateRepo repo, string workTree, string branch)
    {
        var submit = Arv(repo.Temp, workTree, "submit", "-m", "round");
        Assert.AreEqual(0, submit.ExitCode, submit.Stdout + submit.Stderr);

        var info = RepoLocator.Locate(workTree, repo.Git);
        using var store = ArvStore.Open(info);
        var service = new ReviewService(info, store, repo.Git);
        var state = service.FindForBranch(branch) ?? throw new AssertFailedException("no review for " + branch);
        service.SetVerdict(state.Review.Id, state.Rounds[^1].Number, Verdict.Approved, null);
    }

    private static void CommitAll(GateRepo repo, string workTree, string message)
    {
        repo.Temp.RunGitIn(workTree, "add", "-A");
        repo.Temp.RunGitIn(workTree, "commit", "--quiet", "-m", message);
    }

    [TestMethod]
    public void Unapproved_PushIsRejectedByTheHook()
    {
        RequireShell();
        var (repo, remote) = Setup();
        using var _ = repo;
        repo.Temp.WriteFile("a.txt", "a\n");
        CommitAll(repo, repo.Repo.Root, "unreviewed");

        var push = Push(repo.Temp, repo.Repo.Root, "origin", "feature");

        Assert.AreNotEqual(0, push.ExitCode, push.Stdout + push.Stderr);
        StringAssert.Contains(push.Stderr, "arv gate: refs/heads/feature: no review for branch 'feature'.", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, RemoteRef(repo, remote, "feature"));
    }

    [TestMethod]
    public void ApprovedAndCommitted_PushSucceeds()
    {
        RequireShell();
        var (repo, remote) = Setup();
        using var _ = repo;
        repo.Temp.WriteFile("a.txt", "a\n");
        SubmitAndApprove(repo, repo.Repo.Root, "feature");
        CommitAll(repo, repo.Repo.Root, "approved");

        var push = Push(repo.Temp, repo.Repo.Root, "origin", "feature");

        Assert.AreEqual(0, push.ExitCode, push.Stdout + push.Stderr);
        Assert.IsFalse(push.Stderr.Contains("arv gate:", StringComparison.Ordinal), push.Stderr);
        Assert.AreEqual(repo.Temp.RunGit("rev-parse", "HEAD").Trim(), RemoteRef(repo, remote, "feature"));
    }

    [TestMethod]
    public void ApprovedThenChangedCommit_PushIsRejected()
    {
        RequireShell();
        var (repo, remote) = Setup();
        using var _ = repo;
        repo.Temp.WriteFile("a.txt", "a\n");
        SubmitAndApprove(repo, repo.Repo.Root, "feature");
        repo.Temp.WriteFile("a.txt", "changed after approval\n");
        CommitAll(repo, repo.Repo.Root, "not the approved state");

        var push = Push(repo.Temp, repo.Repo.Root, "origin", "feature");

        Assert.AreNotEqual(0, push.ExitCode, push.Stdout + push.Stderr);
        StringAssert.Contains(
            push.Stderr,
            "arv gate: refs/heads/feature: HEAD contains changes that are not in the approved state of review r_1 round 1. Next: " + GateReasons.NextCommitApproved,
            StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, RemoteRef(repo, remote, "feature"));
    }

    [TestMethod]
    public void LinkedWorktree_HookRunsAndFindsTheWorktreeReview()
    {
        RequireShell();
        var (repo, remote) = Setup();
        using var _ = repo;
        var worktree = Path.Combine(repo.Temp.BaseDirectory, "linked worktree");
        repo.Temp.RunGit("worktree", "add", "--quiet", "-b", "wt-branch", worktree);
        File.WriteAllText(Path.Combine(worktree, "w.txt"), "w\n");
        CommitAll(repo, worktree, "unreviewed in worktree");

        // The hook lives in the common hooks directory and runs from the linked worktree.
        var denied = Push(repo.Temp, worktree, "origin", "wt-branch");
        Assert.AreNotEqual(0, denied.ExitCode, denied.Stdout + denied.Stderr);
        StringAssert.Contains(denied.Stderr, "arv gate: refs/heads/wt-branch: no review for branch 'wt-branch'.", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, RemoteRef(repo, remote, "wt-branch"));

        // The store is per worktree; git exports the worktree's GIT_DIR to the hook (FR-032).
        File.WriteAllText(Path.Combine(worktree, "w.txt"), "w approved\n");
        SubmitAndApprove(repo, worktree, "wt-branch");
        CommitAll(repo, worktree, "approved in worktree");

        var allowed = Push(repo.Temp, worktree, "origin", "wt-branch");
        Assert.AreEqual(0, allowed.ExitCode, allowed.Stdout + allowed.Stderr);
        Assert.AreEqual(repo.Temp.RunGitIn(worktree, "rev-parse", "HEAD").Trim(), RemoteRef(repo, remote, "wt-branch"));
    }

    [TestMethod]
    public void NoVerify_BypassesTheHook_DocumentedLimitation()
    {
        RequireShell();
        var (repo, remote) = Setup();
        using var _ = repo;
        repo.Temp.WriteFile("a.txt", "a\n");
        CommitAll(repo, repo.Repo.Root, "unreviewed");

        // git skips pre-push hooks with --no-verify; the hook is a second line, not a guarantee (US4).
        var push = Push(repo.Temp, repo.Repo.Root, "--no-verify", "origin", "feature");

        Assert.AreEqual(0, push.ExitCode, push.Stdout + push.Stderr);
        Assert.AreEqual(repo.Temp.RunGit("rev-parse", "HEAD").Trim(), RemoteRef(repo, remote, "feature"));
    }
}
