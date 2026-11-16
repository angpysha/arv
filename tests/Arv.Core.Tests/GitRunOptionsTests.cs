using System.Text;
using Arv.Core;
using Arv.TestSupport;

namespace Arv.Core.Tests;

[TestClass]
public sealed class GitRunOptionsTests
{
    private static Git GitFor(TempGitRepo repo, params (string Key, string Value)[] extra)
    {
        var environment = new Dictionary<string, string>(repo.GitEnvironment, StringComparer.Ordinal);
        foreach (var (key, value) in extra)
        {
            environment[key] = value;
        }

        return new Git(environment: environment);
    }

    [TestMethod]
    public void Run_WithEnvironment_OverridesForThisCallOnly()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo);
        var options = new GitRunOptions
        {
            Environment = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["GIT_AUTHOR_NAME"] = "per call",
                ["GIT_AUTHOR_EMAIL"] = "per-call@example.invalid",
            },
        };

        var withOptions = git.Run(repo.Root, options, "var", "GIT_AUTHOR_IDENT");
        var without = git.Run(repo.Root, "var", "GIT_AUTHOR_IDENT");

        Assert.IsTrue(withOptions.Success, withOptions.Stderr);
        Assert.StartsWith("per call <per-call@example.invalid> ", withOptions.Stdout);
        Assert.StartsWith("arv tests <arv-tests@example.invalid> ", without.Stdout);
    }

    [TestMethod]
    public void Run_WithEnvironment_OverridesConstructorEnvironment()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo, ("GIT_AUTHOR_NAME", "from constructor"));
        var options = new GitRunOptions
        {
            Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GIT_AUTHOR_NAME"] = "from options" },
        };

        Assert.StartsWith("from constructor <", git.Run(repo.Root, "var", "GIT_AUTHOR_IDENT").Stdout);
        Assert.StartsWith("from options <", git.Run(repo.Root, options, "var", "GIT_AUTHOR_IDENT").Stdout);
    }

    [TestMethod]
    public void Run_WithNullEnvironmentValue_RemovesVariable()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo, ("GIT_AUTHOR_NAME", "from constructor"));
        var options = new GitRunOptions
        {
            Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GIT_AUTHOR_NAME"] = null },
        };

        var result = git.Run(repo.Root, options, "var", "GIT_AUTHOR_IDENT");

        Assert.IsTrue(result.Success, result.Stderr);
        Assert.StartsWith("arv tests <", result.Stdout);
    }

    [TestMethod]
    public void Run_WithStandardInput_PassesBytesToGit()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo);
        var content = Encoding.UTF8.GetBytes("hello\r\nworld\n");
        var expected = repo.RunGit("hash-object", repo.WriteFile("f.bin", "hello\r\nworld\n")).Trim();

        var result = git.Run(repo.Root, new GitRunOptions { StandardInput = content }, "hash-object", "--stdin");

        Assert.IsTrue(result.Success, result.Stderr);
        Assert.AreEqual(expected + "\n", result.Stdout);
    }

    [TestMethod]
    public void Run_WithEmptyOptions_BehavesLikePlainRun()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo);

        var result = git.Run(repo.Root, new GitRunOptions(), "rev-parse", "--is-inside-work-tree");

        Assert.AreEqual(0, result.ExitCode);
        Assert.AreEqual("true\n", result.Stdout);
    }

    [TestMethod]
    public void RunRaw_KeepsCrLfOfBlob()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo);
        var sha = repo.RunGit("hash-object", "-w", repo.WriteFile("crlf.txt", "first\r\nsecond\r\n")).Trim();

        var result = git.RunRaw(repo.Root, null, "cat-file", "blob", sha);

        Assert.IsTrue(result.Success, result.Stderr);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes("first\r\nsecond\r\n"), result.Stdout);
    }

    [TestMethod]
    public void RunRaw_Failure_ReportsExitCodeAndStderr()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo);

        var result = git.RunRaw(repo.Root, null, "cat-file", "blob", "HEAD:missing");

        Assert.IsFalse(result.Success);
        Assert.AreNotEqual(0, result.ExitCode);
        Assert.IsEmpty(result.Stdout);
        Assert.AreNotEqual(string.Empty, result.Stderr);
    }

    [TestMethod]
    public void RunRaw_LargeStandardInputWithStreamingOutput_DoesNotDeadlock()
    {
        using var repo = new TempGitRepo();
        var git = GitFor(repo);
        var sha = repo.RunGit("hash-object", "-w", repo.WriteFile("a.txt", "a\n")).Trim();

        // cat-file --batch-check answers each line while input is still arriving, so output must be
        // drained concurrently with writing more than a pipe buffer of input.
        var line = Encoding.ASCII.GetBytes(sha + "\n");
        var count = (1 << 20) / line.Length + 1;
        var input = new byte[line.Length * count];
        for (var i = 0; i < count; i++)
        {
            line.CopyTo(input, i * line.Length);
        }

        GitRawResult? result = null;
        var task = Task.Run(() => result = git.RunRaw(repo.Root, new GitRunOptions { StandardInput = input }, "cat-file", "--batch-check"));

        Assert.IsTrue(task.Wait(TimeSpan.FromSeconds(60)), "git did not finish: stdin/stdout deadlock.");
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Success, result.Stderr);
        Assert.AreEqual(count, result.Stdout.AsSpan().Count((byte)'\n'));
        Assert.IsTrue(result.Stdout.AsSpan().StartsWith(Encoding.ASCII.GetBytes(sha + " blob 2\n")));
    }
}
