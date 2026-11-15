using Arv.Cli.Cli;
using Arv.Cli.Tests.TestSupport;
using Arv.Core;

namespace Arv.Cli.Tests;

[TestClass]
public sealed class DispatcherTests
{
    private sealed class Harness
    {
        public StringWriter Out { get; } = new();

        public StringWriter Err { get; } = new();

        public Dictionary<string, string> Env { get; } = new(StringComparer.Ordinal);

        public bool StdoutRedirected { get; set; } = true;

        public int Run(IReadOnlyList<ICommand> commands, params string[] args) =>
            Dispatcher.Run(
                args,
                commands,
                new ConsoleIo(Out, Err, "/work/dir", name => Env.TryGetValue(name, out var v) ? v : null, StdoutRedirected));
    }

    private static string Lf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal);

    [TestMethod]
    public void UnknownCommand_PrintsContractMessage()
    {
        var h = new Harness();

        var code = h.Run([new StubCommand("submit", "x")], "foo");

        Assert.AreEqual(1, code);
        Assert.AreEqual("arv: unknown command 'foo'. Run 'arv --help'.\n", Lf(h.Err.ToString()));
        Assert.AreEqual(string.Empty, h.Out.ToString());
    }

    [TestMethod]
    [DataRow("--x")]
    [DataRow("-q")]
    public void UnknownGlobalOption_ExitsWithOne(string option)
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x");

        var code = h.Run([cmd], option, "submit");

        Assert.AreEqual(1, code);
        Assert.AreEqual($"arv: unknown option '{option}'. Run 'arv --help'.\n", Lf(h.Err.ToString()));
        Assert.IsNull(cmd.LastContext, "command must not run");
    }

    [TestMethod]
    public void InvalidFormat_ExitsWithOne()
    {
        var h = new Harness();

        var code = h.Run([new StubCommand("submit", "x")], "--format", "xml", "submit");

        Assert.AreEqual(1, code);
        Assert.AreEqual("arv: invalid --format 'xml' (expected toon or json).\n", Lf(h.Err.ToString()));
    }

    [TestMethod]
    public void InvalidFormat_WithoutCommand_ExitsWithOne()
    {
        var h = new Harness();

        Assert.AreEqual(1, h.Run([], "--format", "xml"));
        Assert.AreEqual("arv: invalid --format 'xml' (expected toon or json).\n", Lf(h.Err.ToString()));
    }

    [TestMethod]
    public void FormatWithoutValue_ExitsWithOne()
    {
        var h = new Harness();

        Assert.AreEqual(1, h.Run([], "--format"));
        StringAssert.StartsWith(h.Err.ToString(), "arv: ", StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("json", OutputFormat.Json)]
    [DataRow("toon", OutputFormat.Toon)]
    public void Format_IsParsedAndPassedToCommand(string value, OutputFormat expected)
    {
        var h = new Harness { StdoutRedirected = false };
        var cmd = new StubCommand("submit", "x");

        Assert.AreEqual(0, h.Run([cmd], "--format", value, "submit"));
        Assert.AreEqual(expected, cmd.LastContext!.Format);

        var h2 = new Harness { StdoutRedirected = false };
        var cmd2 = new StubCommand("submit", "x");
        Assert.AreEqual(0, h2.Run([cmd2], $"--format={value}", "submit"));
        Assert.AreEqual(expected, cmd2.LastContext!.Format);
    }

    [TestMethod]
    public void DefaultFormat_DependsOnStdoutRedirection()
    {
        var redirected = new Harness { StdoutRedirected = true };
        var cmd = new StubCommand("submit", "x");
        redirected.Run([cmd], "submit");
        Assert.AreEqual(OutputFormat.Toon, cmd.LastContext!.Format);
        Assert.IsFalse(cmd.LastContext.StdoutIsTerminal);

        var terminal = new Harness { StdoutRedirected = false };
        var cmd2 = new StubCommand("submit", "x");
        terminal.Run([cmd2], "submit");
        Assert.AreEqual(OutputFormat.Human, cmd2.LastContext!.Format);
        Assert.IsTrue(cmd2.LastContext.StdoutIsTerminal);
    }

    [TestMethod]
    public void Command_ReceivesArgumentsAfterItsName_AndContext()
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x", ctx =>
        {
            ctx.Out.Write("ok\n");
            return 3;
        });

        var code = h.Run([new StubCommand("ask", "y"), cmd], "--debug", "submit", "--help", "--format", "xml", "a");

        Assert.AreEqual(3, code);
        CollectionAssert.AreEqual(new[] { "--help", "--format", "xml", "a" }, cmd.LastContext!.Args.ToArray());
        Assert.AreEqual("/work/dir", cmd.LastContext.WorkingDirectory);
        Assert.AreEqual("ok\n", h.Out.ToString());
        Assert.AreEqual(string.Empty, h.Err.ToString());
    }

    [TestMethod]
    public void CommandLookup_IsCaseSensitive()
    {
        var h = new Harness();

        Assert.AreEqual(1, h.Run([new StubCommand("submit", "x")], "Submit"));
        Assert.AreEqual("arv: unknown command 'Submit'. Run 'arv --help'.\n", Lf(h.Err.ToString()));
    }

    [TestMethod]
    public void ArvException_PrintsMessageWithoutStack()
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x", _ => throw new ArvException("not inside a git work tree."));

        Assert.AreEqual(1, h.Run([cmd], "submit"));
        Assert.AreEqual("arv: not inside a git work tree.\n", Lf(h.Err.ToString()));
    }

    [TestMethod]
    public void ArvException_WithDebug_StillPrintsOnlyMessageFirst()
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x", _ => throw new ArvException("boom."));

        Assert.AreEqual(1, h.Run([cmd], "--debug", "submit"));
        StringAssert.StartsWith(Lf(h.Err.ToString()), "arv: boom.\n", StringComparison.Ordinal);
    }

    [TestMethod]
    public void UnexpectedException_PrintsMessageWithoutStack()
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x", _ => throw new InvalidOperationException("something broke"));

        Assert.AreEqual(1, h.Run([cmd], "submit"));
        Assert.AreEqual("arv: something broke\n", Lf(h.Err.ToString()));
    }

    [TestMethod]
    public void UnexpectedException_WithDebugOption_PrintsStack()
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x", _ => throw new InvalidOperationException("something broke"));

        Assert.AreEqual(1, h.Run([cmd], "--debug", "submit"));
        var err = Lf(h.Err.ToString());
        StringAssert.StartsWith(err, "arv: something broke\n", StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException", err);
        Assert.Contains(" at ", err);
    }

    [TestMethod]
    public void UnexpectedException_WithArvDebugEnv_PrintsStack()
    {
        var h = new Harness();
        h.Env["ARV_DEBUG"] = "1";
        var cmd = new StubCommand("submit", "x", _ => throw new InvalidOperationException("something broke"));

        Assert.AreEqual(1, h.Run([cmd], "submit"));
        var err = Lf(h.Err.ToString());
        StringAssert.StartsWith(err, "arv: something broke\n", StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException", err);
    }

    [TestMethod]
    public void ArvDebugEnv_OtherValues_DoNotEnableStack()
    {
        var h = new Harness();
        h.Env["ARV_DEBUG"] = "0";
        var cmd = new StubCommand("submit", "x", _ => throw new InvalidOperationException("something broke"));

        Assert.AreEqual(1, h.Run([cmd], "submit"));
        Assert.AreEqual("arv: something broke\n", Lf(h.Err.ToString()));
    }

    [TestMethod]
    public void Version_WinsOverOtherGlobalOptions_AndDoesNotRunCommand()
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "x");

        Assert.AreEqual(0, h.Run([cmd], "--format", "xml", "--version", "submit"));
        Assert.AreEqual($"arv {VersionInfo.Current}\n", h.Out.ToString());
        Assert.AreEqual(string.Empty, h.Err.ToString());
        Assert.IsNull(cmd.LastContext);
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    public void Help_ListsRegisteredCommands(string option)
    {
        var h = new Harness();
        var cmd = new StubCommand("submit", "Submit work");

        Assert.AreEqual(0, h.Run([cmd], option));
        Assert.Contains("  submit    Submit work\n", h.Out.ToString());
        Assert.IsNull(cmd.LastContext);
    }

    [TestMethod]
    public void NoArguments_PrintsHelp()
    {
        var h = new Harness();

        Assert.AreEqual(0, h.Run([]));
        Assert.AreEqual(HelpPrinter.Render([]), h.Out.ToString());
    }

    [TestMethod]
    public void OnlyGlobalOptions_PrintsHelp()
    {
        var h = new Harness();

        Assert.AreEqual(0, h.Run([], "--debug", "--format", "json"));
        Assert.AreEqual(HelpPrinter.Render([]), h.Out.ToString());
    }

    [TestMethod]
    public void Registry_IsSortedAndUnique()
    {
        var names = Arv.Cli.Commands.CommandRegistry.All.Select(c => c.Name).ToArray();

        CollectionAssert.AreEqual(names.Order(StringComparer.Ordinal).ToArray(), names);
        Assert.HasCount(names.Length, names.Distinct(StringComparer.Ordinal).ToArray());
    }
}
