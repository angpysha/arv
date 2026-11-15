using System.Text.RegularExpressions;
using Arv.Cli.Cli;
using Arv.Cli.Tests.TestSupport;

namespace Arv.Cli.Tests;

[TestClass]
public sealed partial class VersionAndHelpTests
{
    [GeneratedRegex(@"^arv \d+\.\d+\.\d+(\+[0-9a-f]{7})?\n$")]
    private static partial Regex VersionLine();

    [TestMethod]
    public void Version_PrintsSingleLine_OutsideGitRepository()
    {
        using var dir = new TempDir();

        var result = ArvProcess.Run(dir.Path, "--version");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.MatchesRegex(VersionLine(), result.Stdout);
        Assert.AreEqual(string.Empty, result.Stderr);
        Assert.IsEmpty(Directory.GetFileSystemEntries(dir.Path), "--version must not create files.");
    }

    [TestMethod]
    public void Version_IgnoresRemainingArguments()
    {
        using var dir = new TempDir();

        var result = ArvProcess.Run(dir.Path, "--version", "whatever", "--nope");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.MatchesRegex(VersionLine(), result.Stdout);
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    [DataRow(null)]
    public void Help_PrintsUsageAndCommands(string? arg)
    {
        using var dir = new TempDir();

        var result = arg is null ? ArvProcess.Run(dir.Path) : ArvProcess.Run(dir.Path, arg);

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.Contains("Usage:", result.Stdout);
        Assert.Contains("Commands:", result.Stdout);
        StringAssert.StartsWith(result.Stdout, "arv — local review", StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, result.Stderr);
    }

    [TestMethod]
    public void UnknownCommand_FromProcess_ExitsWithOne()
    {
        using var dir = new TempDir();

        var result = ArvProcess.Run(dir.Path, "foo");

        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(string.Empty, result.Stdout);
        Assert.AreEqual("arv: unknown command 'foo'. Run 'arv --help'.\n", result.Stderr.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("0.1.0+3f2a9c1d8e7b6a5f4e3d2c1b0a9f8e7d6c5b4a39", "0.1.0+3f2a9c1")]
    [DataRow("0.1.0+3f2a9c1", "0.1.0+3f2a9c1")]
    [DataRow("0.1.0", "0.1.0")]
    [DataRow("1.2.3-beta.1+abcdef0123", "1.2.3-beta.1+abcdef0")]
    public void VersionInfo_TrimsCommitShaToSevenCharacters(string informational, string expected)
    {
        Assert.AreEqual(expected, VersionInfo.Format(informational));
    }

    [TestMethod]
    public void HelpText_EmptyRegistry_MatchesContract()
    {
        var expected =
            "arv — local review between a coding agent and a human\n" +
            "\n" +
            "Usage: arv [--format toon|json] [--debug] <command> [args]\n" +
            "\n" +
            "Commands:\n" +
            "  (none yet)\n" +
            "\n" +
            "Run 'arv <command> --help' for command options.\n";

        Assert.AreEqual(expected, HelpPrinter.Render([]));
    }

    [TestMethod]
    public void HelpText_ListsCommandsSortedOrdinally()
    {
        var commands = new ICommand[]
        {
            new StubCommand("submit", "Submit work for review"),
            new StubCommand("Zed", "Upper-case sorts first ordinally"),
            new StubCommand("ask", "Ask a question"),
        };

        var text = HelpPrinter.Render(commands);

        StringAssert.Contains(
            text,
            "Commands:\n" +
            "  Zed       Upper-case sorts first ordinally\n" +
            "  ask       Ask a question\n" +
            "  submit    Submit work for review\n" +
            "\n",
            StringComparison.Ordinal);
    }
}
