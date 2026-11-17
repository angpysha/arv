using System.Security.Cryptography;
using Arv.Core.Gate;
using Arv.Core.Snapshots;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><see cref="TreeNormalizer"/> on real git (R-TREE-1, FR-011…FR-013).</summary>
[TestClass]
public sealed class TreeNormalizerTests
{
    private static readonly AddReplay[] NoAdds = [];

    [TestMethod]
    public void StagedEvilWithApprovedWorkTree_PredictionDiffersFromSnapshot()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "APPROVED\n");
        repo.Submit();
        repo.Approve();
        var approved = repo.LatestTree();

        repo.Temp.WriteFile("a.txt", "EVIL\n");
        repo.Temp.RunGit("add", "a.txt");
        repo.Temp.WriteFile("a.txt", "APPROVED\n");

        Assert.AreEqual(approved, Snapshotter.ComputeTree(repo.Repo, repo.Git), "the snapshot sees the work tree");
        var predicted = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(repo.Repo, repo.Git, NoAdds, all: false));
        Assert.AreNotEqual(approved, predicted, "the commit would record the staged EVIL");
        Assert.AreEqual("EVIL\n", repo.Temp.RunGit("cat-file", "-p", predicted + ":a.txt"));

        var replayed = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(
            repo.Repo, repo.Git, [new AddReplay(repo.Temp.Root, ["-A"])], all: false));
        Assert.AreEqual(approved, replayed, "git add -A before the commit stages the approved state");
    }

    [TestMethod]
    public void CommitAll_DoesNotPickUpUntrackedFiles()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("README.md", "# changed tracked file\n");
        repo.Temp.WriteFile("new.txt", "untracked\n");
        repo.Submit();
        repo.Approve();
        var approved = repo.LatestTree();

        var predicted = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(repo.Repo, repo.Git, NoAdds, all: true));

        Assert.AreNotEqual(approved, predicted);
        var names = repo.Temp.RunGit("ls-tree", "--name-only", predicted);
        Assert.Contains("README.md", names);
        Assert.DoesNotContain("new.txt", names);
        Assert.AreEqual("# changed tracked file\n", repo.Temp.RunGit("cat-file", "-p", predicted + ":README.md"), "-a stages tracked changes");
    }

    [TestMethod]
    public void CommitAll_StagesDeletions()
    {
        using var repo = new GateRepo();
        File.Delete(repo.Temp.PathOf("README.md"));
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Temp.RunGit("add", "b.txt");
        repo.Submit();
        var approved = repo.LatestTree();

        var predicted = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(repo.Repo, repo.Git, NoAdds, all: true));

        Assert.AreEqual(approved, predicted);
    }

    [TestMethod]
    public void ReplayRunsInItsDirectory()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("sub/x", "x1\n");
        repo.Temp.WriteFile("other.txt", "o1\n");
        repo.Temp.Commit("files");
        repo.Temp.WriteFile("sub/x", "x2 changed\n");
        repo.Temp.WriteFile("other.txt", "o2 changed\n");

        var fromSub = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(
            repo.Repo, repo.Git, [new AddReplay(repo.Temp.PathOf("sub"), ["x"])], all: false));
        var fromRoot = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(
            repo.Repo, repo.Git, [new AddReplay(repo.Temp.Root, ["sub/x"])], all: false));

        Assert.AreEqual(fromRoot, fromSub);
        Assert.AreEqual("x2 changed\n", repo.Temp.RunGit("cat-file", "-p", fromSub + ":sub/x"));
        Assert.AreEqual("o1\n", repo.Temp.RunGit("cat-file", "-p", fromSub + ":other.txt"), "only the replayed path is staged");
    }

    [TestMethod]
    public void ReplaysApplyInOrder()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Temp.WriteFile("b.txt", "b\n");
        repo.Submit();
        var approved = repo.LatestTree();

        var predicted = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(
            repo.Repo,
            repo.Git,
            [new AddReplay(repo.Temp.Root, ["a.txt"]), new AddReplay(repo.Temp.Root, ["--", "b.txt"])],
            all: false));

        Assert.AreEqual(approved, predicted);
    }

    [TestMethod]
    public void FailingReplay_Throws()
    {
        using var repo = new GateRepo();

        var e = Assert.ThrowsExactly<ArvException>(() => Unchanged(repo, () => TreeNormalizer.PredictCommitTree(
            repo.Repo, repo.Git, [new AddReplay(repo.Temp.Root, ["missing.txt"])], all: false)));
        StringAssert.StartsWith(e.Message, "cannot replay 'git add'");
    }

    [TestMethod]
    public void CommittedArvGitignore_IsNormalizedAway()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "approved\n");
        repo.Submit();
        repo.Approve();
        var approved = repo.LatestTree();

        repo.Temp.Commit("approved state"); // git add -A picks up .arv/.gitignore
        var headTree = repo.Temp.RunGit("rev-parse", "HEAD^{tree}").Trim();
        Assert.Contains(".arv", repo.Temp.RunGit("ls-tree", "--name-only", "HEAD"));
        Assert.AreNotEqual(approved, headTree);

        var normalized = Unchanged(repo, () => TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "HEAD"));

        Assert.AreEqual(approved, normalized);
        Assert.AreEqual(Snapshotter.ComputeTree(repo.Repo, repo.Git), normalized);
    }

    [TestMethod]
    public void PredictionAfterAddAll_StripsArv()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "approved\n");
        repo.Submit();
        var approved = repo.LatestTree();

        var predicted = Unchanged(repo, () => TreeNormalizer.PredictCommitTree(
            repo.Repo, repo.Git, [new AddReplay(repo.Temp.Root, ["-A"])], all: false));

        Assert.AreEqual(approved, predicted);
    }

    [TestMethod]
    public void TreeWithoutArv_FastPathReturnsTheTree()
    {
        using var repo = new GateRepo();
        var head = repo.Temp.RunGit("rev-parse", "HEAD^{tree}").Trim();

        Assert.AreEqual(head, Unchanged(repo, () => TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "HEAD")));
        Assert.AreEqual(head, Unchanged(repo, () => TreeNormalizer.WithoutArv(repo.Repo, repo.Git, head)));
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void OnlyTopLevelArvIsStripped()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile(".arv/x", "top\n");
        repo.Temp.WriteFile("sub/.arv/x", "nested\n");
        repo.Temp.WriteFile(".arvx", "sibling\n");
        repo.Temp.Commit("arv-like paths");

        var normalized = Unchanged(repo, () => TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "HEAD"));

        var names = repo.Temp.RunGit("ls-tree", "-r", "--name-only", normalized)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        CollectionAssert.AreEquivalent(new[] { ".arvx", "README.md", "sub/.arv/x" }, names);
    }

    [TestMethod]
    public void WithoutArv_FromSubdirectoryRepoInfoStillUsesRoot()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("sub/a.txt", "a\n");
        repo.Temp.WriteFile(".arv/x", "top\n");
        repo.Temp.Commit("files");
        var located = RepoLocator.Locate(repo.Temp.PathOf("sub"), repo.Git);

        var normalized = TreeNormalizer.WithoutArv(located, repo.Git, "HEAD");

        Assert.DoesNotContain(".arv", repo.Temp.RunGit("ls-tree", "--name-only", normalized));
    }

    [TestMethod]
    public void UnknownTreeish_Throws()
    {
        using var repo = new GateRepo();

        Assert.ThrowsExactly<ArvException>(() => TreeNormalizer.WithoutArv(repo.Repo, repo.Git, "no-such-ref"));
    }

    /// <summary>
    /// Runs <paramref name="action"/> and asserts the real index file is byte-identical before and
    /// after. Nothing else runs in between: status-like commands may refresh the index themselves.
    /// </summary>
    private static T Unchanged<T>(GateRepo repo, Func<T> action)
    {
        var indexPath = Path.Combine(repo.Temp.Root, ".git", "index");
        var before = Hash(indexPath);
        try
        {
            return action();
        }
        finally
        {
            Assert.AreEqual(before, Hash(indexPath), "the real index must not be written");
        }
    }

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
