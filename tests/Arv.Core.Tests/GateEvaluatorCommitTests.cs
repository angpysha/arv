using Arv.Core.Gate;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>Builders and assertions shared by the gate evaluator tests.</summary>
internal static class GateTestKit
{
    public static readonly string[] AddAll = ["-A"];

    public static CommitAction Commit(
        GateRepo repo,
        bool all = false,
        bool dryRun = false,
        string? pathLimited = null,
        IReadOnlyList<AddReplay>? adds = null,
        string? blocking = null,
        string? interactiveAdd = null) =>
        new(repo.Repo.Root, all, dryRun, pathLimited, adds ?? [], blocking, interactiveAdd);

    public static AddReplay AddReplayAll(GateRepo repo) => new(repo.Repo.Root, AddAll);

    public static PushAction Push(GateRepo repo, string? remote = null, string? refspec = null, bool dryRun = false, string? disallowed = null) =>
        new(repo.Repo.Root, remote, refspec, dryRun, disallowed);

    public static PullRequestAction PullRequest(GateRepo repo, string? head = null, bool dryRun = false) =>
        new(repo.Repo.Root, head, dryRun);

    /// <summary>Writes <c>a.txt</c>, submits and approves it: the work tree equals the approved round.</summary>
    public static void SubmitAndApprove(GateRepo repo, string content = "a\n")
    {
        repo.Temp.WriteFile("a.txt", content);
        repo.Submit();
        repo.Approve();
    }

    /// <summary>
    /// <see cref="SubmitAndApprove"/>, then a real <c>git add -A &amp;&amp; git commit</c>; the commit also
    /// contains <c>.arv/.gitignore</c>, which does not ignore itself.
    /// </summary>
    public static void ApproveAndCommit(GateRepo repo)
    {
        SubmitAndApprove(repo);
        repo.Temp.Commit("approved");
    }

    /// <summary>A bare repository next to the work tree, added as <c>origin</c>.</summary>
    public static string AddBareOrigin(GateRepo repo)
    {
        var bare = Path.Combine(repo.Temp.BaseDirectory, "remote with space.git");
        Directory.CreateDirectory(bare);
        repo.Temp.RunGitIn(bare, "init", "--bare", "--quiet");
        repo.Temp.RunGit("remote", "add", "origin", bare);
        return bare;
    }

    public static void AssertOpen(GateDecision decision, GateRepo repo)
    {
        Assert.IsTrue(decision.IsOpen, decision.Reason);
        Assert.IsNull(decision.Reason);
        Assert.AreEqual(repo.Last!.Review.Format(), decision.Review);
        Assert.AreEqual(repo.Last.Round, decision.Round);
        Assert.AreEqual(GateReasons.NextApproved, decision.Next);
    }

    public static void AssertSame(GateDecision expected, GateDecision actual)
    {
        Assert.IsFalse(actual.IsOpen, "expected a closed gate");
        Assert.AreEqual(expected, actual);
    }

    public static void AssertFailed(GateDecision decision)
    {
        Assert.IsFalse(decision.IsOpen);
        Assert.IsNotNull(decision.Reason);
        StringAssert.StartsWith(decision.Reason, "the arv gate failed: ", StringComparison.Ordinal);
        Assert.AreEqual(GateReasons.NextFix, decision.Next);
    }

    public static void CorruptDatabase(GateRepo repo) =>
        repo.Temp.WriteFile(".arv/arv.db", "this is not a sqlite database, just some garbage bytes to fill a page\n");
}

/// <summary><see cref="GateEvaluator"/> for <c>git commit</c>, the work tree and non-repository actions (FR-001…FR-004, FR-011…FR-014, FR-023).</summary>
[TestClass]
public sealed class GateEvaluatorCommitTests
{
    // ---- EvaluateWorkTree (FR-004) ----------------------------------------------------------

    [TestMethod]
    public void WorkTree_NoReview_IsClosedAndCreatesNoArv()
    {
        using var repo = new GateRepo();

        var decision = GateEvaluator.EvaluateWorkTree(repo.Repo, repo.Git);

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void WorkTree_Approved_IsOpen()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        GateTestKit.AssertOpen(GateEvaluator.EvaluateWorkTree(repo.Repo, repo.Git), repo);
    }

    [TestMethod]
    public void WorkTree_ChangedAfterApproval_IsFilesChanged()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);
        repo.Temp.WriteFile("a.txt", "changed\n");

        var decision = GateEvaluator.EvaluateWorkTree(repo.Repo, repo.Git);

        GateTestKit.AssertSame(GateReasons.FilesChanged(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void WorkTree_CorruptDatabase_IsFailedWithoutException()
    {
        using var repo = new GateRepo();
        GateTestKit.CorruptDatabase(repo);

        GateTestKit.AssertFailed(GateEvaluator.EvaluateWorkTree(repo.Repo, repo.Git));
    }

    // ---- approval state (FR-001, FR-023) ----------------------------------------------------

    [TestMethod]
    public void Commit_NoReview_IsClosed() // US1-3
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo));

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), decision);
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void Commit_ArvDirectoryWithoutDatabase_IsNoReview()
    {
        using var repo = new GateRepo();
        repo.Temp.CreateDirectory(".arv");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo));

        GateTestKit.AssertSame(GateReasons.NoReview("feature"), decision);
    }

    [TestMethod]
    public void Commit_Pending_IsClosed() // US1-1
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo));

        GateTestKit.AssertSame(GateReasons.Pending(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_ChangesRequested_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.RequestChanges();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo));

        GateTestKit.AssertSame(GateReasons.ChangesRequested(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_ClosedReview_IsClosed()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);
        repo.Service.Close(repo.Last!.Review);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: [GateTestKit.AddReplayAll(repo)]));

        GateTestKit.AssertSame(GateReasons.ReviewClosed(repo.Last.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_NewRoundAfterApproval_IsPending()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);
        repo.Temp.WriteFile("a.txt", "second\n");
        repo.Submit();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: [GateTestKit.AddReplayAll(repo)]));

        GateTestKit.AssertSame(GateReasons.Pending(repo.Last!.Review, 2), decision);
    }

    [TestMethod]
    public void Commit_CorruptDatabase_IsFailedWithoutException() // FR-003
    {
        using var repo = new GateRepo();
        GateTestKit.CorruptDatabase(repo);

        GateTestKit.AssertFailed(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo)));
    }

    [TestMethod]
    public void Commit_DetachedHead_IsClosed()
    {
        using var repo = new GateRepo();
        repo.Temp.RunGit("switch", "--quiet", "--detach");

        GateTestKit.AssertSame(GateReasons.Detached(), GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo)));
        GateTestKit.AssertSame(GateReasons.Detached(), GateEvaluator.EvaluateWorkTree(repo.Repo, repo.Git));
    }

    [TestMethod]
    public void Commit_RepositoryWithoutCommits_IsClosed()
    {
        using var temp = new TempGitRepo();
        temp.WriteFile("a.txt", "a\n");
        var git = new Git(environment: temp.GitEnvironment);
        var info = RepoLocator.Locate(temp.Root, git);
        var commit = new CommitAction(info.Root, false, false, null, [new AddReplay(info.Root, GateTestKit.AddAll)], null, null);

        GateTestKit.AssertSame(GateReasons.NoCommits(), GateEvaluator.Evaluate(info, git, commit));
        GateTestKit.AssertSame(GateReasons.NoCommits(), GateEvaluator.EvaluateWorkTree(info, git));
    }

    // ---- forms (FR-014, FR-013) -------------------------------------------------------------

    [TestMethod]
    public void Commit_DryRun_PassesWithoutReview()
    {
        using var repo = new GateRepo();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, dryRun: true));

        Assert.AreEqual(GateDecision.Pass, decision);
    }

    [TestMethod]
    public void Commit_PathLimited_IsClosedEvenWhenApproved()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, pathLimited: "a.txt"));

        GateTestKit.AssertSame(GateReasons.PathLimited(), decision);
    }

    [TestMethod]
    public void Commit_PathLimited_WinsOverMissingReview()
    {
        // Forms are checked before the review state: they close regardless of it (FR-014).
        using var repo = new GateRepo();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, pathLimited: "--only"));

        GateTestKit.AssertSame(GateReasons.PathLimited(), decision);
    }

    [TestMethod]
    public void Commit_InteractiveAdd_IsClosed()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, interactiveAdd: "-p"));

        GateTestKit.AssertSame(GateReasons.InteractiveAdd(), decision);
    }

    [TestMethod]
    public void Commit_BlockingSegment_IsClosed()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, blocking: "npm run fmt"));

        GateTestKit.AssertSame(GateReasons.SegmentBeforeCommit("npm run fmt"), decision);
    }

    // ---- trees (FR-011, FR-012) -------------------------------------------------------------

    [TestMethod]
    public void Commit_AddAllReplayAfterApproval_IsOpen() // US2-1
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);
        var before = repo.Temp.Snapshot();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: [GateTestKit.AddReplayAll(repo)]));

        GateTestKit.AssertOpen(decision, repo);
        Assert.AreEqual(before, repo.Temp.Snapshot(), "the real index and work tree must not change");
    }

    [TestMethod]
    public void Commit_AddAllReplayThenRealCommit_RecordsTheApprovedTree() // US2-1
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);
        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: [GateTestKit.AddReplayAll(repo)])), repo);

        repo.Temp.Commit("approved");

        Assert.AreEqual(repo.LatestTree(), TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "HEAD"));
    }

    [TestMethod]
    public void Commit_AllWithApprovedTrackedChanges_IsOpen() // US2-2
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("README.md", "# changed\n");
        repo.Submit();
        repo.Approve();
        // .arv/ is untracked: commit -a leaves it out, and the comparison ignores it anyway.

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, all: true)), repo);
    }

    [TestMethod]
    public void Commit_NothingStaged_IsOpen()
    {
        // An empty subset of the approval brings nothing unapproved; git itself refuses the empty commit.
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo)), repo);
    }

    [TestMethod]
    public void Commit_SubsetOfApprovedFiles_IsOpen() // partial approval
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();
        var adds = new[] { new AddReplay(repo.Repo.Root, ["a.txt"]) };

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: adds)), repo);
    }

    [TestMethod]
    public void Commit_RestAfterPartialCommit_IsOpen() // partial approval, second commit
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.RunGit("add", "a.txt");
        repo.Temp.RunGit("commit", "--quiet", "-m", "part one");

        var adds = new[] { GateTestKit.AddReplayAll(repo) };
        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: adds)), repo);
    }

    [TestMethod]
    public void Commit_LeavesApprovedDeletionOut_IsOpen() // partial approval keeps a file the round deletes
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("old.txt", "old\n");
        repo.Temp.Commit("old");
        File.Delete(repo.Temp.PathOf("old.txt"));
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Approve();
        var adds = new[] { new AddReplay(repo.Repo.Root, ["a.txt"]) };

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: adds)), repo);
    }

    [TestMethod]
    public void Commit_SubsetWithUnapprovedStagedContent_IsCommitMismatch()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();
        // b.txt staged with content the human never saw, then restored in the work tree.
        repo.Temp.WriteFile("b.txt", "EVIL\n");
        repo.Temp.RunGit("add", "b.txt");
        repo.Temp.WriteFile("b.txt", "b\n");
        var adds = new[] { new AddReplay(repo.Repo.Root, ["a.txt"]) };

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: adds));

        GateTestKit.AssertSame(GateReasons.CommitMismatch(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_StagedContentDiffersFromApprovedWorkTree_IsCommitMismatch() // US1-4
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);
        repo.Temp.WriteFile("a.txt", "EVIL\n");
        repo.Temp.RunGit("add", "a.txt");
        repo.Temp.WriteFile("a.txt", "a\n");
        GateTestKit.AssertOpen(GateEvaluator.EvaluateWorkTree(repo.Repo, repo.Git), repo);

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo));

        GateTestKit.AssertSame(GateReasons.CommitMismatch(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_AllAfterFileChanged_IsFilesChanged() // US1-2: the work-tree check runs first
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("README.md", "# approved\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.WriteFile("README.md", "# changed after approval\n");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, all: true));

        GateTestKit.AssertSame(GateReasons.FilesChanged(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_AllWithNewUntrackedFile_IsFilesChanged() // US2-4
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("README.md", "# approved\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.WriteFile("new.txt", "not reviewed\n");

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, all: true));

        // add -u brings the predicted tree to the approval, but the snapshot has new.txt.
        GateTestKit.AssertSame(GateReasons.FilesChanged(repo.Last!.Review, 1), decision);
    }

    [TestMethod]
    public void Commit_AllWithApprovedUntrackedFile_IsOpen()
    {
        // commit -a leaves the untracked approved a.txt out: a subset of the approval (here empty).
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, all: true)), repo);
    }

    [TestMethod]
    public void Commit_FailingAddReplay_IsFailed()
    {
        using var repo = new GateRepo();
        GateTestKit.SubmitAndApprove(repo);

        var decision = GateEvaluator.Evaluate(
            repo.Repo,
            repo.Git,
            GateTestKit.Commit(repo, adds: [new AddReplay(repo.Repo.Root, ["no-such-file.txt"])]));

        GateTestKit.AssertFailed(decision);
    }

    [TestMethod]
    public void Commit_WithArvGitignoreCommittedBefore_IsOpen()
    {
        // .arv/.gitignore committed earlier: it is in HEAD and the index, and is left out of both sides.
        using var repo = new GateRepo();
        GateTestKit.ApproveAndCommit(repo);
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        repo.Approve();

        GateTestKit.AssertOpen(GateEvaluator.Evaluate(repo.Repo, repo.Git, GateTestKit.Commit(repo, adds: [GateTestKit.AddReplayAll(repo)])), repo);
    }

    // ---- non-repository actions -------------------------------------------------------------

    [TestMethod]
    public void Tamper_IsProtected()
    {
        using var repo = new GateRepo();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, new TamperAction(repo.Repo.Root, ".claude/settings.json"));

        GateTestKit.AssertSame(GateReasons.Protected(".claude/settings.json"), decision);
    }

    [TestMethod]
    public void Unresolvable_IsClosed()
    {
        using var repo = new GateRepo();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, new UnresolvableAction(repo.Repo.Root, "command substitution"));

        GateTestKit.AssertSame(GateReasons.Unresolvable("command substitution"), decision);
    }

    [TestMethod]
    public void UnresolvedDirectory_IsClosed()
    {
        using var repo = new GateRepo();

        var decision = GateEvaluator.Evaluate(repo.Repo, repo.Git, new DirectoryAction(repo.Repo.Root, "$HOME/x"));

        GateTestKit.AssertSame(GateReasons.UnresolvedDirectory("$HOME/x"), decision);
    }
}
