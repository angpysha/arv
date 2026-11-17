using Arv.Cli.Daemon;
using Arv.Cli.Daemon.Api;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Cli.Tests.Daemon;

[TestClass]
public sealed class DaemonFilesTests
{
    private static DaemonInfoDto Info(int pid, int port = 7878) =>
        new(pid, port, $"http://127.0.0.1:{port}/", Path.Combine(Path.GetTempPath(), "repo"), "2026-11-17T10:21:03.123Z", "0.1.0");

    [TestMethod]
    public void Lock_IsExclusiveWhileHeld_AndReacquirableAfterDispose()
    {
        using var dir = new TempDir();

        Assert.IsTrue(DaemonLock.TryAcquire(dir.Path, out var first));
        Assert.IsNotNull(first);
        Assert.IsTrue(File.Exists(Path.Combine(dir.Path, DaemonLock.FileName)));

        // FileShare.None conflicts within one process too (flock per open file description on Unix).
        Assert.IsFalse(DaemonLock.TryAcquire(dir.Path, out var second));
        Assert.IsNull(second);

        first.Dispose();

        Assert.IsTrue(DaemonLock.TryAcquire(dir.Path, out var third));
        third!.Dispose();
        Assert.IsTrue(File.Exists(Path.Combine(dir.Path, DaemonLock.FileName)), "lock file is kept on release");
    }

    [TestMethod]
    public void Write_ThenTryRead_RoundTripsAllFields()
    {
        using var dir = new TempDir();
        var info = Info(4242);

        DaemonFile.Write(dir.Path, info);

        Assert.AreEqual(info, DaemonFile.TryRead(dir.Path));
        Assert.IsFalse(File.Exists(Path.Combine(dir.Path, "daemon.json.tmp")));
        var text = File.ReadAllText(DaemonFile.PathIn(dir.Path));
        StringAssert.Contains(text, "\"started_at\":");
        Assert.IsTrue(text.EndsWith('\n'));
    }

    [TestMethod]
    public void Write_ReplacesExistingFile()
    {
        using var dir = new TempDir();
        DaemonFile.Write(dir.Path, Info(1, 7000));

        DaemonFile.Write(dir.Path, Info(2, 7001));

        Assert.AreEqual(Info(2, 7001), DaemonFile.TryRead(dir.Path));
        Assert.IsFalse(File.Exists(Path.Combine(dir.Path, "daemon.json.tmp")));
    }

    [TestMethod]
    public void TryRead_MissingOrGarbage_IsNull()
    {
        using var dir = new TempDir();
        Assert.IsNull(DaemonFile.TryRead(dir.Path));

        File.WriteAllText(DaemonFile.PathIn(dir.Path), "not json {");
        Assert.IsNull(DaemonFile.TryRead(dir.Path));

        File.WriteAllText(DaemonFile.PathIn(dir.Path), "{\"pid\":1}");
        Assert.IsNull(DaemonFile.TryRead(dir.Path));
    }

    [TestMethod]
    public void DeleteIfOwned_KeepsForeignPid_DeletesOwn()
    {
        using var dir = new TempDir();
        DaemonFile.Write(dir.Path, Info(100));

        DaemonFile.DeleteIfOwned(dir.Path, 200);
        Assert.IsTrue(File.Exists(DaemonFile.PathIn(dir.Path)));

        DaemonFile.DeleteIfOwned(dir.Path, 100);
        Assert.IsFalse(File.Exists(DaemonFile.PathIn(dir.Path)));

        DaemonFile.DeleteIfOwned(dir.Path, 100); // missing file: no throw
    }

    [TestMethod]
    public void BrowserLauncher_RefusesNonLoopbackUrl()
    {
        using var err = new StringWriter();
        Assert.IsFalse(BrowserLauncher.TryOpen("https://example.com/", err));
        Assert.IsFalse(BrowserLauncher.TryOpen("http://localhost:7878/", err));
        Assert.AreEqual(string.Empty, err.ToString());
    }
}
