using Arv.Cli.Cli;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>FR-025, SC-007: opening the store never changes the user's work tree, index or refs.</summary>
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
}
