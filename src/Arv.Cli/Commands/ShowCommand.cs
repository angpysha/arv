using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Repo;
using Arv.Core.Reviews;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv show [&lt;review-id&gt;]</c> (contracts/cli.md "arv show", FR-035…FR-037): prints the state of
/// a review, or of the current branch's review without an id. Exit code 0 for a latest-round verdict
/// of <c>approved</c> or <c>pending</c>, 2 for <c>changes_requested</c> (also for a closed review);
/// errors are <see cref="ArvException"/>s, which the dispatcher prints with exit code 1.
/// </summary>
public sealed class ShowCommand : ICommand
{
    /// <summary>The latest round's verdict is <c>changes_requested</c> (docs/plan.md §4.3).</summary>
    public const int ExitChangesRequested = 2;

    internal const string DetachedHead = "HEAD is detached; pass a review id.";

    private const string Usage =
        "Usage: arv show [<review-id>]\n"
        + "\n"
        + "Prints the review state: latest round, verdict, summary and open threads.\n"
        + "Without an id, shows the current branch's review.\n"
        + "\n"
        + "Exit codes: 0 approved or pending, 2 changes requested, 1 error.\n";

    private static readonly string[] Flags = ["--help", "-h"];

    public string Name => "show";

    public string Summary => "Show the state of a review";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // Arguments, the id and HEAD are checked before ctx.Store, which creates .arv/ on first access.
        var args = ArgReader.Parse(Name, ctx.Args, Flags, []);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return Dispatcher.ExitOk;
        }

        if (args.Positionals.Count > 1)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[1]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        ReviewState state;
        if (args.Positionals.Count == 1)
        {
            var text = args.Positionals[0];
            if (!ReviewId.TryParse(text, out var id))
            {
                throw new ArvException($"invalid review id '{text}' (expected r_<number>).");
            }

            state = new ReviewService(ctx.Repo, ctx.Store, ctx.Git).Get(id);
        }
        else
        {
            var branch = CurrentBranch(ctx);
            state = new ReviewService(ctx.Repo, ctx.Store, ctx.Git).FindForBranch(branch)
                ?? throw new ArvException($"no review for branch '{branch}'. Run arv submit -m <summary>.");
        }

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => ShowOutput.Json(state),
            OutputFormat.Toon => ShowOutput.Toon(state),
            _ => ShowOutput.Human(state),
        });

        return ShowOutput.LatestRound(state).Verdict == Verdict.ChangesRequested
            ? ExitChangesRequested
            : Dispatcher.ExitOk;
    }

    /// <summary>The checked-out branch; a detached HEAD gets the <c>show</c> text instead of the submit one.</summary>
    private static string CurrentBranch(CommandContext ctx)
    {
        try
        {
            return RepoState.GetHead(ctx.Repo, ctx.Git).Branch;
        }
        catch (ArvException ex) when (string.Equals(ex.Message, RepoState.DetachedHead, StringComparison.Ordinal))
        {
            throw new ArvException(DetachedHead, ex);
        }
    }
}
