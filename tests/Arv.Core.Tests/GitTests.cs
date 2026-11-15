using Arv.Core;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class GitTests
{
    [TestMethod]
    public void Run_GitVersion_Succeeds()
    {
        var result = new Git().Run(Path.GetTempPath(), "--version");

        Assert.AreEqual(0, result.ExitCode);
        Assert.StartsWith("git version ", result.Stdout);
        Assert.EndsWith("\n", result.Stdout);
    }

    [TestMethod]
    public void ExecutablePath_IsFoundInPath()
    {
        var git = new Git();

        var expectedName = OperatingSystem.IsWindows() ? "git.exe" : "git";
        Assert.AreEqual(expectedName, Path.GetFileName(git.ExecutablePath), ignoreCase: OperatingSystem.IsWindows());
        Assert.IsTrue(Path.IsPathFullyQualified(git.ExecutablePath));
    }

    [TestMethod]
    public void Run_NormalizesCrLfInStdout()
    {
        using var repo = new TempGitRepo();
        var file = repo.WriteFile("crlf.txt", "first\r\nsecond\r\n");
        var sha = repo.RunGit("hash-object", "-w", file).Trim();

        var result = new Git().Run(repo.Root, "cat-file", "-p", sha);

        Assert.AreEqual(0, result.ExitCode);
        Assert.AreEqual("first\nsecond\n", result.Stdout);
    }

    [TestMethod]
    public void Run_CapturesStderrAndExitCode()
    {
        using var repo = new TempGitRepo();

        var result = new Git().Run(repo.Root, "rev-parse", "--verify", "--quiet", "no-such-ref");

        Assert.AreNotEqual(0, result.ExitCode);
        Assert.IsFalse(result.Success);
        Assert.AreEqual(string.Empty, result.Stdout);
    }

    [TestMethod]
    public void Run_WithEmptyPath_ThrowsGitNotFound()
    {
        var git = new Git(searchPath: string.Empty);

        var ex = Assert.ThrowsExactly<ArvException>(() => git.Run(Path.GetTempPath(), "--version"));
        Assert.AreEqual("git executable not found in PATH.", ex.Message);
    }

    [TestMethod]
    public void Run_WithPathWithoutGit_ThrowsGitNotFound()
    {
        using var repo = new TempGitRepo();
        var emptyDir = Path.Combine(repo.BaseDirectory, "no-git-here");
        Directory.CreateDirectory(emptyDir);
        var git = new Git(searchPath: emptyDir + Path.PathSeparator + emptyDir);

        var ex = Assert.ThrowsExactly<ArvException>(() => git.Run(repo.Root, "--version"));
        Assert.AreEqual("git executable not found in PATH.", ex.Message);
    }

    [TestMethod]
    public void RepoLocator_WithoutGit_ThrowsGitNotFound()
    {
        using var repo = new TempGitRepo();

        var ex = Assert.ThrowsExactly<ArvException>(() => RepoLocator.Locate(repo.Root, new Git(searchPath: string.Empty)));
        Assert.AreEqual("git executable not found in PATH.", ex.Message);
    }
}
