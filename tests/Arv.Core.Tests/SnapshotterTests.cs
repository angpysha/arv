using Arv.Core;
using Arv.Core.Snapshots;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class SnapshotterTests
{
    private static Git GitFor(TempGitRepo repo) => new(environment: repo.GitEnvironment);

    private static RepoInfo Locate(TempGitRepo repo, string? directory = null) =>
        RepoLocator.Locate(directory ?? repo.Root, GitFor(repo));

    private static string Tree(TempGitRepo repo) => Snapshotter.ComputeTree(Locate(repo), GitFor(repo));

    /// <summary>Paths in <paramref name="tree"/> (recursive), sorted ordinally.</summary>
    private static string[] Files(TempGitRepo repo, string tree) =>
        repo.RunGit("-c", "core.quotepath=off", "ls-tree", "-r", "--name-only", tree)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static string Show(TempGitRepo repo, string tree, string path) =>
        repo.RunGit("cat-file", "blob", tree + ":" + path);

    [TestMethod]
    [DataRow(".arv/\n")]
    [DataRow(".arv\n")]
    [DataRow("/.arv/\n")]
    [DataRow("/.arv/arv.db\n/.arv/daemon.json\n")]
    public void ComputeTree_ArvDirectoryCoveredByGitignore_SucceedsAndExcludesArv(string gitignore)
    {
        // git exits 1 on an exclude pathspec naming an ignored path; the snapshot must still work.
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".gitignore", gitignore);
        repo.WriteFile(".arv/arv.db", "db");
        repo.WriteFile(".arv/daemon.json", "{}");
        repo.WriteFile(".arv/.gitignore", "arv.db\n");
        repo.WriteFile("src/new.txt", "new\n");

        var tree = Tree(repo);

        CollectionAssert.AreEqual(new[] { ".gitignore", "README.md", "src/new.txt" }, Files(repo, tree));
    }

    [TestMethod]
    public void ComputeTree_NewFileInNewNestedDirectory_IsIncluded()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("a/b/c/new.txt", "new\n");

        var tree = Tree(repo);

        CollectionAssert.AreEqual(new[] { "README.md", "a/b/c/new.txt" }, Files(repo, tree));
        Assert.AreEqual("new\n", Show(repo, tree, "a/b/c/new.txt"));
    }

    [TestMethod]
    public void ComputeTree_EmptyFile_IsIncluded()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("empty.txt", string.Empty);

        var tree = Tree(repo);

        CollectionAssert.Contains(Files(repo, tree), "empty.txt");
        Assert.AreEqual(string.Empty, Show(repo, tree, "empty.txt"));
    }

    [TestMethod]
    public void ComputeTree_DeletedFile_IsAbsent()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("gone.txt", "x\n");
        repo.Commit("add gone");
        File.Delete(repo.PathOf("gone.txt"));

        var tree = Tree(repo);

        CollectionAssert.DoesNotContain(Files(repo, tree), "gone.txt");
    }

    [TestMethod]
    public void ComputeTree_HonorsGitignore_AndKeepsForceAddedTrackedFile()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".gitignore", "*.log\n");
        repo.WriteFile("keep.log", "forced\n");
        repo.RunGit("add", "-f", "keep.log");
        repo.Commit("force-add");
        repo.WriteFile("keep.log", "forced, modified\n");
        repo.WriteFile("ignored.log", "ignored\n");

        var tree = Tree(repo);
        var files = Files(repo, tree);

        CollectionAssert.DoesNotContain(files, "ignored.log");
        CollectionAssert.Contains(files, "keep.log");
        Assert.AreEqual("forced, modified\n", Show(repo, tree, "keep.log"));
    }

    [TestMethod]
    public void ComputeTree_StagedThenModified_UsesWorkTree_AndLeavesRealIndexAlone()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("f.txt", "staged\n");
        repo.RunGit("add", "f.txt");
        repo.WriteFile("f.txt", "work tree\n");
        var indexPath = Path.Combine(repo.Root, ".git", "index");
        var indexBytes = File.ReadAllBytes(indexPath);
        var indexTime = File.GetLastWriteTimeUtc(indexPath);
        var before = repo.Snapshot();

        var tree = Tree(repo);

        Assert.AreEqual("work tree\n", Show(repo, tree, "f.txt"));
        CollectionAssert.AreEqual(indexBytes, File.ReadAllBytes(indexPath));
        Assert.AreEqual(indexTime, File.GetLastWriteTimeUtc(indexPath));
        Assert.AreEqual(before, repo.Snapshot());
    }

    [TestMethod]
    public void ComputeTree_ExcludesArvDirectory()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".arv/arv.db", "db");
        repo.WriteFile(".arv/notes.txt", "notes");

        var tree = Tree(repo);

        CollectionAssert.AreEqual(new[] { "README.md" }, Files(repo, tree));
    }

    [TestMethod]
    public void ComputeTree_ExcludesArvDirectory_EvenWhenCommitted()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".arv/f", "committed\n");
        repo.Commit("commit .arv");
        repo.WriteFile(".arv/f", "changed\n");
        repo.WriteFile(".arv/g", "new\n");

        var tree = Tree(repo);

        CollectionAssert.AreEqual(new[] { "README.md" }, Files(repo, tree));
    }

    [TestMethod]
    public void ComputeTree_IsDeterministic_AndMatchesGitsOwnTree()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("src/a.txt", "a\n");
        repo.WriteFile("b.txt", "b\r\n");

        var first = Tree(repo);
        var second = Tree(repo);
        Assert.AreEqual(first, second);

        repo.Commit("everything");
        Assert.AreEqual(repo.RunGit("rev-parse", "HEAD^{tree}").Trim(), Tree(repo));
        Assert.AreEqual(first, Tree(repo));
    }

    [TestMethod]
    public void ComputeTree_NestedRepositoryWithoutCommit_Throws()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var nested = repo.CreateDirectory("nested");
        repo.RunGitIn(nested, "init", "--quiet");
        repo.WriteFile("nested/file.txt", "x\n");

        var ex = Assert.ThrowsExactly<ArvException>(() => Tree(repo));

        Assert.StartsWith("cannot snapshot the work tree: ", ex.Message);
        Assert.DoesNotContain("\n", ex.Message);
    }

    [TestMethod]
    public void ComputeTree_FromSubdirectory_SnapshotsWholeWorkTree()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("top.txt", "top\n");
        var sub = repo.CreateDirectory("sub/deeper");
        repo.WriteFile("sub/deeper/inner.txt", "inner\n");

        var fromRoot = Tree(repo);
        var fromSub = Snapshotter.ComputeTree(Locate(repo, sub), GitFor(repo));

        Assert.AreEqual(fromRoot, fromSub);
        CollectionAssert.AreEqual(new[] { "README.md", "sub/deeper/inner.txt", "top.txt" }, Files(repo, fromSub));
    }

    [TestMethod]
    public void ComputeTree_InLinkedWorktree_UsesThatWorktreesState()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var worktree = Path.Combine(repo.BaseDirectory, "linked");
        repo.RunGit("worktree", "add", "--quiet", "-b", "feature", worktree);
        File.WriteAllText(Path.Combine(worktree, "only-in-linked.txt"), "linked\n");
        repo.WriteFile("only-in-main.txt", "main\n");
        var mainIndex = File.ReadAllBytes(Path.Combine(repo.Root, ".git", "index"));

        var info = Locate(repo, worktree);
        var tree = Snapshotter.ComputeTree(info, GitFor(repo));

        CollectionAssert.AreEqual(new[] { "README.md", "only-in-linked.txt" }, Files(repo, tree));
        CollectionAssert.AreEqual(mainIndex, File.ReadAllBytes(Path.Combine(repo.Root, ".git", "index")));
    }

    [TestMethod]
    public void ComputeTree_WithoutIndexFile_SeedsFromHead()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".gitignore", "*.log\n");
        repo.WriteFile("keep.log", "forced\n");
        repo.RunGit("add", "-f", "keep.log");
        repo.Commit("more");
        var expected = Tree(repo);
        var indexPath = Path.Combine(repo.Root, ".git", "index");
        File.Delete(indexPath);

        var tree = Tree(repo);

        // An empty seed would drop the force-added, ignored keep.log; only read-tree HEAD keeps it.
        Assert.AreEqual(expected, tree);
        CollectionAssert.Contains(Files(repo, tree), "keep.log");
        Assert.IsFalse(File.Exists(indexPath));
    }

    [TestMethod]
    public void ComputeTree_RepositoryWithoutCommits_Works()
    {
        using var repo = new TempGitRepo();
        repo.WriteFile("first.txt", "1\n");

        var tree = Tree(repo);

        CollectionAssert.AreEqual(new[] { "first.txt" }, Files(repo, tree));
    }

    [TestMethod]
    public void CreateCommit_WithoutUserIdentityAndUseConfigOnly_Succeeds()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.RunGit("config", "--unset", "user.name");
        repo.RunGit("config", "--unset", "user.email");
        repo.RunGit("config", "user.useConfigOnly", "true");
        repo.RunGit("config", "commit.gpgSign", "true");
        repo.WriteFile("f.txt", "f\n");
        var head = repo.RunGit("rev-parse", "HEAD").Trim();
        var refsBefore = repo.RunGit("for-each-ref");
        var info = Locate(repo);
        var git = GitFor(repo);

        var tree = Snapshotter.ComputeTree(info, git);
        var commit = Snapshotter.CreateCommit(info, git, tree, head, "arv snapshot r_1/1");

        Assert.AreEqual(tree, repo.RunGit("rev-parse", commit + "^{tree}").Trim());
        Assert.AreEqual(head, repo.RunGit("rev-parse", commit + "^").Trim());
        Assert.AreEqual("arv <arv@localhost>\narv <arv@localhost>\narv snapshot r_1/1\n",
            repo.RunGit("log", "-1", "--format=%an <%ae>%n%cn <%ce>%n%B", commit).TrimEnd('\n') + "\n");
        Assert.AreEqual(refsBefore, repo.RunGit("for-each-ref"));
        Assert.AreEqual(head, repo.RunGit("rev-parse", "HEAD").Trim());
    }

    [TestMethod]
    public void ComputeTree_LeavesNoTempIndexFiles()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("f.txt", "f\n");
        var before = TempIndexFiles();

        _ = Tree(repo);

        var leaked = Leaked(before);
        Assert.IsEmpty(leaked, string.Join(", ", leaked));
    }

    [TestMethod]
    public void ComputeTree_Failure_LeavesNoTempIndexFiles()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var nested = repo.CreateDirectory("nested");
        repo.RunGitIn(nested, "init", "--quiet");
        var before = TempIndexFiles();

        Assert.ThrowsExactly<ArvException>(() => Tree(repo));

        var leaked = Leaked(before);
        Assert.IsEmpty(leaked, string.Join(", ", leaked));
    }

    [TestMethod]
    public void TempIndex_Dispose_DeletesFileAndLock()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var index = TempIndex.Create(Locate(repo), GitFor(repo));
        var path = index.Path;
        File.WriteAllText(path + ".lock", string.Empty);

        Assert.IsTrue(File.Exists(path));
        Assert.AreEqual(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(Path.GetDirectoryName(path)! + Path.DirectorySeparatorChar));
        Assert.StartsWith("arv-index-", Path.GetFileName(path));

        index.Dispose();

        Assert.IsFalse(File.Exists(path));
        Assert.IsFalse(File.Exists(path + ".lock"));
    }

    /// <summary>
    /// New <c>arv-index-*</c> files that stay around; polls briefly so a snapshot in flight in another
    /// test process (Cli tests run in parallel) is not mistaken for a leak.
    /// </summary>
    private static string[] Leaked(string[] before)
    {
        var leaked = TempIndexFiles().Except(before, StringComparer.Ordinal).ToArray();
        for (var attempt = 0; attempt < 20 && leaked.Length > 0; attempt++)
        {
            Thread.Sleep(100);
            leaked = leaked.Where(File.Exists).ToArray();
        }

        return leaked;
    }

    private static string[] TempIndexFiles() =>
        Directory.EnumerateFiles(Path.GetTempPath(), "arv-index-*").ToArray();

    // Parallel submits on Windows CI (MultiProcessTests.ParallelSubmit_*) failed with the first message.
    [TestMethod]
    [DataRow("error: unable to write file .git/objects/40/cfec50bc867335aff77c66859999807483a537: Permission denied\n", true)]
    [DataRow("error: insufficient permission for adding an object to repository database .git/objects\n", true)]
    [DataRow("fatal: not a valid object name HEAD\n", false)]
    [DataRow("error: unable to write file index.lock: Permission denied\n", false)]
    public void IsConcurrentObjectWriteFailure_RecognizesBusyObjectFiles(string stderr, bool expected) =>
        Assert.AreEqual(expected, Snapshotter.IsConcurrentObjectWriteFailure(stderr));
}
