using System.Text;
using Arv.Core;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary><c>.arv/.gitignore</c> upkeep on <see cref="ArvStore.Open(RepoInfo)"/> (contracts/core-api-additions.md §3 of 003).</summary>
[TestClass]
public sealed class StoreGitignoreTests
{
    private const string Content001 = "arv.db\narv.db-wal\narv.db-shm\n";
    private const string FullContent = "arv.db\narv.db-wal\narv.db-shm\ndaemon.*\n";

    private static readonly Git Git = new();

    private static void Open(TempGitRepo repo)
    {
        using (ArvStore.Open(RepoLocator.Locate(repo.Root, Git)))
        {
        }
    }

    private static string Read(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    [TestMethod]
    public void Content001_GetsDaemonLineAppended()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", Content001);

        Open(repo);

        Assert.AreEqual(FullContent, Read(gitignore));
    }

    [TestMethod]
    public void CrlfFile_OnlyDaemonLineAppended_CrlfLinesIntact()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", "arv.db\r\narv.db-wal\r\narv.db-shm\r\n");

        Open(repo);

        Assert.AreEqual("arv.db\r\narv.db-wal\r\narv.db-shm\r\ndaemon.*\n", Read(gitignore));
    }

    [TestMethod]
    public void NoTrailingNewline_NewlineWrittenBeforeMissingLines()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", "arv.db\narv.db-wal");

        Open(repo);

        Assert.AreEqual("arv.db\narv.db-wal\narv.db-shm\ndaemon.*\n", Read(gitignore));
    }

    [TestMethod]
    public void UserLines_PreservedInOrder()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", "zzz\n  arv.db-shm  \n# note\narv.db\naaa\n");

        Open(repo);

        Assert.AreEqual("zzz\n  arv.db-shm  \n# note\narv.db\naaa\narv.db-wal\ndaemon.*\n", Read(gitignore));
    }

    [TestMethod]
    public void SecondOpen_DoesNotDuplicate()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", "custom\n" + Content001);

        Open(repo);
        var afterFirst = File.ReadAllBytes(gitignore);
        Open(repo);

        CollectionAssert.AreEqual(afterFirst, File.ReadAllBytes(gitignore));
        Assert.AreEqual("custom\n" + FullContent, Read(gitignore));
    }

    [TestMethod]
    public void AllLinesPresent_FileUntouched()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", "daemon.*\r\narv.db-shm\narv.db-wal\narv.db");
        File.SetLastWriteTimeUtc(gitignore, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var bytes = File.ReadAllBytes(gitignore);
        var mtime = File.GetLastWriteTimeUtc(gitignore);

        Open(repo);

        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(gitignore));
        Assert.AreEqual(mtime, File.GetLastWriteTimeUtc(gitignore));
    }

    [TestMethod]
    public void ReadOnlyExistingFile_OpenSucceeds()
    {
        using var repo = new TempGitRepo();
        var gitignore = repo.WriteFile(".arv/.gitignore", Content001);
        UnixFileMode? originalMode = null;
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(gitignore, File.GetAttributes(gitignore) | FileAttributes.ReadOnly);
        }
        else
        {
            originalMode = File.GetUnixFileMode(gitignore);
            File.SetUnixFileMode(gitignore, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        try
        {
            using (var store = ArvStore.Open(RepoLocator.Locate(repo.Root, Git)))
            {
                Assert.AreEqual(2, store.SchemaVersion);
            }
        }
        finally
        {
            // Restore write access so the temp repo can be deleted (Windows refuses to delete read-only files).
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(gitignore, File.GetAttributes(gitignore) & ~FileAttributes.ReadOnly);
            }
            else
            {
                File.SetUnixFileMode(gitignore, originalMode!.Value);
            }
        }
    }

    [TestMethod]
    public void DaemonFiles_AreIgnoredByGit()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.WriteFile(".arv/.gitignore", Content001);

        Open(repo);
        repo.WriteFile(".arv/daemon.json", "{}\n");
        repo.WriteFile(".arv/daemon.lock", string.Empty);
        repo.WriteFile(".arv/daemon.json.tmp", "{}\n");

        var ignored = repo.RunGit("check-ignore", ".arv/daemon.json", ".arv/daemon.lock", ".arv/daemon.json.tmp")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToArray();
        Assert.AreEqual(".arv/daemon.json,.arv/daemon.lock,.arv/daemon.json.tmp", string.Join(",", ignored));

        var status = repo.RunGit("status", "--porcelain", "--untracked-files=all");
        Assert.AreEqual("?? .arv/.gitignore\n", status.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
