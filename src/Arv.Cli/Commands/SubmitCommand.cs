using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Reviews;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv submit -m &lt;summary&gt; [--target &lt;branch&gt;]</c> (contracts/cli.md "arv submit"): snapshots the
/// work tree as a new round of the branch's review. Errors are <see cref="ArvException"/>s, which the
/// dispatcher prints as <c>arv: &lt;message&gt;</c> with exit code 1.
/// </summary>
public sealed class SubmitCommand : ICommand
{
    internal const string PathsNotSupported = "--paths is not supported yet; path filters arrive with artifact review.";

    private const string Usage =
        "Usage: arv submit -m <summary> [--target <branch>]\n"
        + "\n"
        + "Snapshots the work tree and submits it as a new round of the current branch's review.\n"
        + "\n"
        + "Options:\n"
        + "  -m, --message <summary>    round summary (required)\n"
        + "  --target <branch>          target branch; defaults to the review's target or main\n";

    private static readonly string[] Flags = ["--help", "-h"];
    private static readonly string[] Options = ["-m", "--message", "--target"];

    public string Name => "submit";

    public string Summary => "Snapshot the work tree as a new review round";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // Everything is validated before ctx.Repo / ctx.Store, which create .arv/ on first access.
        RejectPaths(ctx.Args);
        var args = ArgReader.Parse(Name, ctx.Args, Flags, Options);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return Dispatcher.ExitOk;
        }

        if (args.Positionals.Count > 0)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[0]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        var shortMessage = args.Get("-m");
        var longMessage = args.Get("--message");
        if (shortMessage is not null && longMessage is not null)
        {
            throw new ArvException("option '--message' specified more than once.");
        }

        var summary = shortMessage ?? longMessage ?? throw new ArvException("option '--message' is required.");
        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "summary must not be empty.");
        }

        var service = new ReviewService(ctx.Repo, ctx.Store, ctx.Git);
        var result = service.Submit(summary, args.Get("--target"));

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => SubmitOutput.Json(result),
            OutputFormat.Toon => SubmitOutput.Toon(result),
            _ => SubmitOutput.Human(result, service.Get(result.Review).Review.TargetBranch),
        });
        return Dispatcher.ExitOk;
    }

    /// <summary><c>--paths</c> is checked before parsing so a bare <c>--paths</c> gets the contract text, not "requires a value".</summary>
    private static void RejectPaths(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--", StringComparison.Ordinal))
            {
                return;
            }

            if (Array.IndexOf(Options, arg) >= 0)
            {
                i++; // its value, e.g. -m "--paths is mentioned in the summary"
                continue;
            }

            if (string.Equals(arg, "--paths", StringComparison.Ordinal)
                || arg.StartsWith("--paths=", StringComparison.Ordinal))
            {
                throw new ArvException(PathsNotSupported);
            }
        }
    }
}
