using Arv.Cli.Cli;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>US3: commands get lazy access to the repository and the store (FR-010, FR-013, SC-006).</summary>
[TestClass]
public sealed class DispatcherRepoTests
{
    private static (int Code, string Out, string Err) Run(string workingDirectory, IReadOnlyList<ICommand> commands, params string[] args)
    {
        var @out = new StringWriter();
        var err = new StringWriter();
        var code = Dispatcher.Run(args, commands, new ConsoleIo(@out, err, workingDirectory, _ => null, stdoutIsRedirected: true));
        return (code, @out.ToString(), err.ToString());
    }

    private static StubCommand StoreCommand() => new("probe", "opens the store", ctx =>
    {
        ctx.Out.Write(ctx.Store.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return 0;
    });

    [TestMethod]
    public void StubCommand_AppearsInHelp_WithSummary()
    {
        var (code, @out, _) = Run(Path.GetTempPath(), [new StubCommand("probe", "opens the store")], "--help");

        Assert.AreEqual(0, code);
        StringAssert.Contains(@out, "probe");
        StringAssert.Contains(@out, "opens the store");
        Assert.IsFalse(@out.Contains("(none yet)", StringComparison.Ordinal));
    }

    [TestMethod]
    public void StoreAccess_FromSubdirectory_CreatesDatabaseAtRepoRoot()
    {
        using var repo = new TempGitRepo();
        var sub = repo.CreateDirectory(Path.Combine("a", "b"));

        var (code, @out, err) = Run(sub, [StoreCommand()], "probe");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual("2", @out);
        Assert.IsTrue(File.Exists(Path.Combine(repo.Root, ".arv", "arv.db")));
        Assert.IsFalse(Directory.Exists(Path.Combine(sub, ".arv")));
    }

    [TestMethod]
    public void StoreAccess_OutsideRepository_FailsWithContractMessage()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arv-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (code, _, err) = Run(dir, [StoreCommand()], "probe");

            Assert.AreEqual(1, code);
            Assert.AreEqual("arv: not inside a git work tree.\n", err.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.IsFalse(Directory.Exists(Path.Combine(dir, ".arv")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public void CommandWithoutRepoAccess_DoesNotCreateArvDirectory()
    {
        using var repo = new TempGitRepo();
        var noop = new StubCommand("noop", "does nothing", _ => 0);

        var (code, _, err) = Run(repo.Root, [noop], "noop");

        Assert.AreEqual(0, code, err);
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    public void RepoAccess_ExposesWorkTreeRoot()
    {
        using var repo = new TempGitRepo();
        string? root = null;
        var cmd = new StubCommand("where", "prints root", ctx => { root = ctx.Repo.Root; return 0; });

        var (code, _, err) = Run(repo.CreateDirectory("x"), [cmd], "where");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(repo.Root, root);
    }

    [TestMethod]
    public void GitAccess_IsAvailableToCommands()
    {
        using var repo = new TempGitRepo();
        Arv.Core.Git? git = null;
        var cmd = new StubCommand("gitty", "reads git", ctx => { git = ctx.Git; return 0; });

        var (code, _, err) = Run(repo.Root, [cmd], "gitty");

        Assert.AreEqual(0, code, err);
        Assert.IsNotNull(git);
    }
}
