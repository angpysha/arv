using Arv.Cli.Cli;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Cli.Tests;

/// <summary>
/// FR-025, SC-007 (001): opening the store never changes the user's work tree, index or refs.
/// SC-004 (002): <c>submit</c>, a repeated <c>submit</c> and <c>show</c> leave the work tree, index,
/// HEAD and refs outside <c>refs/arv/</c> as they were. 005: so do <c>wait</c> and <c>reply</c>.
/// </summary>
[TestClass]
public sealed class WorkTreeUntouchedTests
{
    [TestMethod]
    public void OpeningStore_LeavesWorkTreeIndexAndRefsUnchanged()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("tracked.txt", "v1\n");
        repo.RunGit("add", "tracked.txt");
        repo.RunGit("commit", "-q", "-m", "tracked");
        repo.WriteFile("tracked.txt", "v2 unstaged\n");
        repo.WriteFile("staged.txt", "staged\n");
        repo.RunGit("add", "staged.txt");
        repo.WriteFile(Path.Combine("dir", "new.txt"), "untracked\n");
        var before = repo.Snapshot();

        var cmd = new StubCommand("probe", "opens the store", ctx => { _ = ctx.Store.SchemaVersion; return 0; });
        var err = new StringWriter();
        var code = Dispatcher.Run(["probe"], [cmd], new ConsoleIo(new StringWriter(), err, repo.Root, _ => null, stdoutIsRedirected: true));

        Assert.AreEqual(0, code, err.ToString());
        Assert.IsTrue(File.Exists(Path.Combine(repo.Root, ".arv", "arv.db")));
        Assert.AreEqual(before, repo.Snapshot());
    }

    /// <summary>
    /// A feature branch with every kind of local state at once: unstaged change, staged new file,
    /// staged then modified again (MM), untracked file in a new nested directory, ignored file,
    /// and a deleted tracked file.
    /// </summary>
    private static TempGitRepo MixedStateRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile("tracked.txt", "v1\n");
        repo.WriteFile("both.txt", "base\n");
        repo.WriteFile("doomed.txt", "bye\n");
        repo.WriteFile(".gitignore", "*.log\nbuild/\n");
        repo.Commit("tracked");
        repo.SwitchNewBranch("feature");

        repo.WriteFile("tracked.txt", "v2 unstaged\n");
        repo.WriteFile("staged.txt", "staged\n");
        repo.RunGit("add", "staged.txt");
        repo.WriteFile("both.txt", "staged version\n");
        repo.RunGit("add", "both.txt");
        repo.WriteFile("both.txt", "work tree version\n");
        File.Delete(repo.PathOf("doomed.txt"));
        repo.WriteFile("dir/sub/new.txt", "untracked\n");
        repo.WriteFile("debug.log", "ignored\n");
        repo.WriteFile("build/out.bin", "ignored dir\n");
        return repo;
    }

    /// <summary><see cref="TempGitRepo.Snapshot"/> plus the raw bytes of <c>.git/index</c> (arv uses a temporary index).</summary>
    private static string State(TempGitRepo repo) =>
        repo.Snapshot(excludeArvRefs: true)
        + "# index file\n"
        + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(repo.Root, ".git", "index"))))
        + "\n";

    private static void AssertSnapshotUnchanged(TempGitRepo repo, string before, string step) =>
        Assert.AreEqual(before, State(repo), $"state changed after {step}");

    [TestMethod]
    public void SubmitRepeatedSubmitAndShow_LeaveWorkTreeIndexHeadAndRefsUnchanged()
    {
        using var repo = MixedStateRepo();
        var before = State(repo);
        StringAssert.Contains(before, "debug.log", "the snapshot must see ignored files");
        StringAssert.Contains(before, "dir/sub/new.txt", "the snapshot must see untracked files");

        var first = RunArv(repo, "submit", "-m", "first");
        Assert.AreEqual(0, first.ExitCode, first.Stderr);
        StringAssert.StartsWith(Lf(first.Stdout), "review: r_1\nround: 1\n");
        AssertSnapshotUnchanged(repo, before, "submit");

        var again = RunArv(repo, "submit", "-m", "again");
        Assert.AreEqual(0, again.ExitCode, again.Stderr);
        StringAssert.Contains(Lf(again.Stdout), "\nunchanged: true\n");
        AssertSnapshotUnchanged(repo, before, "repeated submit");

        var show = RunArv(repo, "show");
        Assert.AreEqual(0, show.ExitCode, show.Stderr);
        AssertSnapshotUnchanged(repo, before, "show");

        var json = RunArv(repo, "--format", "json", "show");
        Assert.AreEqual(0, json.ExitCode, json.Stderr);
        AssertSnapshotUnchanged(repo, before, "show --format json");

        // Only arv's own snapshot ref was added.
        Assert.HasCount(1, SnapshotRefs(repo));
    }

    [TestMethod]
    public void SecondRoundFromChangedState_LeavesWorkTreeIndexHeadAndRefsUnchanged()
    {
        using var repo = MixedStateRepo();
        Assert.AreEqual(0, RunArv(repo, "submit", "-m", "first").ExitCode);

        repo.WriteFile("dir/sub/new.txt", "untracked, edited\n");
        repo.WriteFile("staged2.txt", "second staged\n");
        repo.RunGit("add", "staged2.txt");
        var before = State(repo);

        var second = RunArv(repo, "submit", "-m", "second");
        Assert.AreEqual(0, second.ExitCode, second.Stderr);
        StringAssert.StartsWith(Lf(second.Stdout), "review: r_1\nround: 2\n");
        AssertSnapshotUnchanged(repo, before, "second submit");

        var show = RunArv(repo, "show", "r_1");
        Assert.AreEqual(0, show.ExitCode, show.Stderr);
        AssertSnapshotUnchanged(repo, before, "show r_1");
        Assert.HasCount(2, SnapshotRefs(repo));
    }

    [TestMethod]
    public void ShowWithoutReview_OnDirtyTree_LeavesStateUnchanged()
    {
        using var repo = MixedStateRepo();
        var before = State(repo);

        var show = RunArv(repo, "show");

        Assert.AreEqual(1, show.ExitCode, show.Stderr);
        AssertSnapshotUnchanged(repo, before, "show without a review");
        Assert.IsEmpty(SnapshotRefs(repo));
    }

    [TestMethod]
    public void WaitAndReply_LeaveWorkTreeIndexHeadAndRefsUnchanged()
    {
        using var repo = MixedStateRepo();
        Assert.AreEqual(0, RunArv(repo, "submit", "-m", "first").ExitCode);
        using (var s = new OpenedService(repo))
        {
            s.Service.CreateThread(new Arv.Core.Reviews.NewThread(
                new Arv.Core.Reviews.ReviewId(1), 1, "dir/sub/new.txt", Arv.Core.Reviews.Side.New, 1, 1,
                Arv.Core.Reviews.ThreadType.Nit, "Rename it", Arv.Core.Reviews.Author.Human));
        }

        var before = State(repo);
        var refs = SnapshotRefs(repo);

        var wait = RunArv(repo, "wait", "--timeout", "0");
        Assert.AreEqual(3, wait.ExitCode, wait.Stderr);
        AssertSnapshotUnchanged(repo, before, "wait --timeout 0");

        var reply = RunArv(repo, "reply", "t1", "-m", "Renamed", "--fixed");
        Assert.AreEqual(0, reply.ExitCode, reply.Stderr);
        AssertSnapshotUnchanged(repo, before, "reply --fixed");

        CollectionAssert.AreEqual(refs, SnapshotRefs(repo));
    }
}
