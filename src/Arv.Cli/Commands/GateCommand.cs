using System.Text;
using Arv.Cli.Cli;
using Arv.Cli.Hooks;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Gate;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv gate</c> (specs/006-gate-and-init/contracts/cli.md "arv gate", FR-004…FR-010, FR-032):
/// without a flag it checks the work tree against the approved round of the current branch;
/// <c>--hook</c> decides an agent tool call from the hook JSON on stdin; <c>--pre-push</c> checks the
/// refs git is about to push. Exit codes: 0 open, 2 closed, 1 error — except in <c>--hook</c> mode,
/// where every failure is a deny with code 2 (FR-009), because agents let a call through on any
/// other non-zero code.
/// </summary>
public sealed class GateCommand : ICommand
{
    /// <summary>The gate is closed.</summary>
    public const int ExitClosed = 2;

    /// <summary>Upper bound of the hook JSON on stdin.</summary>
    public const int MaxHookInputBytes = 1024 * 1024;

    internal const string HookFlag = "--hook";
    internal const string PrePushFlag = "--pre-push";

    private const string Usage =
        "Usage: arv gate\n"
        + "       arv gate --hook\n"
        + "       arv gate --pre-push <remote> <url>\n"
        + "\n"
        + "Checks that the current state is approved.\n"
        + "Without a flag, compares the work tree with the approved round of the current branch's review.\n"
        + "\n"
        + "Options:\n"
        + "  --hook                      agent hook: reads the tool call JSON from stdin; prints nothing on allow,\n"
        + "                              a deny JSON line on stdout and the reason on stderr otherwise\n"
        + "  --pre-push <remote> <url>   git pre-push hook: reads the refs to push from stdin\n"
        + "\n"
        + "Exit codes: 0 open, 2 closed, 1 error (with --hook every error is a deny with code 2).\n";

    private static readonly string[] Flags = [HookFlag, PrePushFlag, "--help", "-h"];

    private readonly Func<Stream> stdin;
    private readonly Func<string, string?> environment;

    /// <param name="stdin">Opens stdin; a seam for tests.</param>
    /// <param name="environment">Environment lookup (<c>CLAUDE_PROJECT_DIR</c>, <c>COPILOT_PROJECT_DIR</c>); a seam for tests.</param>
    public GateCommand(Func<Stream>? stdin = null, Func<string, string?>? environment = null)
    {
        this.stdin = stdin ?? Console.OpenStandardInput;
        this.environment = environment ?? Environment.GetEnvironmentVariable;
    }

    public string Name => "gate";

    public string Summary => "Check that the current state is approved";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // --hook is detected before any parsing: from here on nothing may end with code 1 (FR-009).
        if (ctx.Args.Any(a => string.Equals(a, HookFlag, StringComparison.Ordinal) || a.StartsWith(HookFlag + "=", StringComparison.Ordinal)))
        {
            return RunHookSafely(ctx);
        }

        var args = ArgReader.Parse(Name, ctx.Args, Flags, []);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return Dispatcher.ExitOk;
        }

        if (args.Has(PrePushFlag))
        {
            if (args.Positionals.Count < 2)
            {
                throw new ArvException($"option '{PrePushFlag}' requires <remote> and <url>. Run 'arv {Name} --help'.");
            }

            if (args.Positionals.Count > 2)
            {
                throw Unexpected(args.Positionals[2]);
            }

            return RunPrePush(ctx, args.Positionals[0]);
        }

        if (args.Positionals.Count > 0)
        {
            throw Unexpected(args.Positionals[0]);
        }

        var decision = GateEvaluator.EvaluateWorkTree(ctx.Repo, ctx.Git);
        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => GateOutput.Json(decision),
            OutputFormat.Toon => GateOutput.Toon(decision),
            _ => GateOutput.Human(decision),
        });

        return decision.IsOpen ? Dispatcher.ExitOk : ExitClosed;
    }

    private ArvException Unexpected(string argument) =>
        new($"unexpected argument '{argument}' for '{Name}'. Run 'arv {Name} --help'.");

    // ---- --hook ----------------------------------------------------------------------------

    private int RunHookSafely(CommandContext ctx)
    {
        GateDecision decision;
        try
        {
            decision = RunHook(ctx);
        }
#pragma warning disable CA1031 // FR-009: any failure in --hook is a deny, never an exit code an agent lets through.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            decision = GateReasons.Failed(ex.Message);
        }

        if (decision.IsOpen)
        {
            return Dispatcher.ExitOk; // Allow prints nothing (FR-008).
        }

        var (stdout, stderr) = HookResponse.Deny(decision.Reason ?? "the gate is closed.", decision.Next);
        ctx.Out.Write(stdout);
        ctx.Err.Write(stderr);
        return ExitClosed;
    }

    private GateDecision RunHook(CommandContext ctx)
    {
        foreach (var arg in ctx.Args)
        {
            if (!string.Equals(arg, HookFlag, StringComparison.Ordinal))
            {
                throw new ArvException($"unexpected argument '{arg}' for '{Name} {HookFlag}'");
            }
        }

        if (ctx.Args.Count != 1)
        {
            throw new ArvException($"option '{HookFlag}' specified more than once");
        }

        var hookEvent = HookInput.Parse(ReadHookInput());
        if (hookEvent.Texts.Count == 0 && hookEvent.Paths.Count == 0)
        {
            return GateDecision.Pass;
        }

        var cwd = !string.IsNullOrEmpty(hookEvent.Cwd) && Path.IsPathFullyQualified(hookEvent.Cwd)
            ? Path.GetFullPath(hookEvent.Cwd)
            : ctx.WorkingDirectory;
        var project = NonEmpty(environment("CLAUDE_PROJECT_DIR")) ?? NonEmpty(environment("COPILOT_PROJECT_DIR"));
        var projectDirectory = project is null ? cwd : Path.GetFullPath(project, ctx.WorkingDirectory);
        var mode = IsPowerShell(hookEvent.ToolName) ? LexMode.PowerShell : LexMode.Posix;

        foreach (var text in hookEvent.Texts)
        {
            var decision = GateHook.EvaluateCommand(ctx.Git, projectDirectory, cwd, text, mode);
            if (!decision.IsOpen)
            {
                return decision;
            }
        }

        foreach (var path in hookEvent.Paths)
        {
            var decision = GateHook.EvaluatePath(ctx.Git, projectDirectory, cwd, path);
            if (!decision.IsOpen)
            {
                return decision;
            }
        }

        return GateDecision.Pass;
    }

    /// <summary>Reads all of stdin, at most <see cref="MaxHookInputBytes"/>; more is an error.</summary>
    private byte[] ReadHookInput()
    {
        using var input = stdin();
        var buffer = new byte[MaxHookInputBytes + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = input.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        if (total > MaxHookInputBytes)
        {
            throw new ArvException("the hook input is larger than 1 MiB");
        }

        return buffer.AsSpan(0, total).ToArray();
    }

    private static bool IsPowerShell(string? toolName) =>
        string.Equals(toolName, "powershell", StringComparison.OrdinalIgnoreCase)
        || string.Equals(toolName, "write_powershell", StringComparison.OrdinalIgnoreCase);

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    // ---- --pre-push ------------------------------------------------------------------------

    private int RunPrePush(CommandContext ctx, string remote)
    {
        var repo = ctx.Repo;
        string text;
        using (var input = stdin())
        using (var reader = new StreamReader(input, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            text = reader.ReadToEnd();
        }

        var results = PrePushEvaluator.Evaluate(repo, ctx.Git, remote, text.Split('\n'));
        var closed = 0;
        foreach (var (remoteRef, decision) in results)
        {
            if (decision.IsOpen)
            {
                continue;
            }

            closed++;
            var line = $"{HookResponse.Prefix}{remoteRef}: {decision.Reason} Next: {decision.Next}".ReplaceLineEndings(" ");
            ctx.Err.Write(line + "\n");
        }

        return closed == 0 ? Dispatcher.ExitOk : ExitClosed;
    }
}
