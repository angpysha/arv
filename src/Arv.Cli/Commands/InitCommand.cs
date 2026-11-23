using Arv.Cli.Cli;
using Arv.Cli.Init;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Storage;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv init [--git-hook]</c> (contracts/cli.md "arv init", FR-026…FR-031): creates <c>.arv/</c> and
/// installs the <c>.gitignore</c> block, the Claude Code and Copilot hooks, the <c>AGENTS.md</c> block
/// and, with <c>--git-hook</c>, the git <c>pre-push</c> hook. Idempotent: a second run reports every
/// file as <c>unchanged</c>. Only files inside the repository (and its git directory) are touched.
/// Errors are <see cref="ArvException"/>s, which the dispatcher prints with exit code 1; files handled
/// before the failing one stay as written.
/// </summary>
public sealed class InitCommand : ICommand
{
    internal const string ArvDisplayPath = ".arv/";

    private const string Usage =
        "Usage: arv init [--git-hook]\n"
        + "\n"
        + "Sets up arv in this repository: creates .arv/, adds the arv block to .gitignore and AGENTS.md,\n"
        + "and installs the agent hooks in .claude/settings.json and .github/hooks/arv.json.\n"
        + "Running it again changes nothing that is already in place.\n"
        + "\n"
        + "Options:\n"
        + "  --git-hook    also install the git pre-push hook (arv gate --pre-push)\n";

    private static readonly string[] Flags = ["--git-hook", "--help", "-h"];

    private readonly Func<string, string?> environment;

    /// <param name="environment">Environment lookup used to find <c>arv</c> on <c>PATH</c>; a seam for tests.</param>
    public InitCommand(Func<string, string?>? environment = null)
    {
        this.environment = environment ?? Environment.GetEnvironmentVariable;
    }

    public string Name => "init";

    public string Summary => "Set up arv and agent hooks in this repository";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // Arguments are checked before ctx.Repo / ctx.Store, so --help works outside a repository.
        var args = ArgReader.Parse(Name, ctx.Args, Flags, []);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return Dispatcher.ExitOk;
        }

        if (args.Positionals.Count > 0)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[0]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        var root = ctx.Repo.Root;
        var files = new List<InstallResult>();

        var databasePath = Path.Combine(root, ArvStore.DirectoryName, ArvStore.DatabaseFileName);
        var databaseExisted = File.Exists(databasePath);
        _ = ctx.Store;
        files.Add(new InstallResult(ArvDisplayPath, databaseExisted ? InstallAction.Unchanged : InstallAction.Created));

        files.Add(MarkedBlock.Install(
            root, ".gitignore", HookTemplates.GitignoreBeginMarker, HookTemplates.GitignoreEndMarker, HookTemplates.GitignoreBlockBody));
        files.Add(ClaudeSettingsFile.Install(root));
        files.Add(CopilotHooksFile.Install(root));
        files.Add(MarkedBlock.Install(
            root, "AGENTS.md", HookTemplates.AgentsBeginMarker, HookTemplates.AgentsEndMarker, HookTemplates.AgentsBlockBody));
        if (args.Has("--git-hook"))
        {
            files.Add(PrePushHookFile.Install(ctx.Repo, ctx.Git));
        }

        var warnings = new List<string>();
        if (!PathProbe.IsOnPath("arv", environment))
        {
            warnings.Add(InitOutput.NotOnPathWarning);
        }

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => InitOutput.Json(files, warnings),
            OutputFormat.Toon => InitOutput.Toon(files, warnings),
            _ => InitOutput.Human(files, warnings),
        });

        return Dispatcher.ExitOk;
    }
}
