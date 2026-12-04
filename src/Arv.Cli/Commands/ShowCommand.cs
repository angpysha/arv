using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Lessons;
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
    public const int ExitChangesRequested = ExitCodes.ChangesRequested;

    internal const string DetachedHead = ReviewLookup.DetachedHead;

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

        var id = ReviewLookup.ParseId(args.Positionals.Count == 1 ? args.Positionals[0] : null);
        var state = ReviewLookup.Resolve(ctx, id);
        var lessons = new LessonService(ctx.Repo, ctx.Store).Requests(state.Review.Id);

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => ShowOutput.Json(state, lessons),
            OutputFormat.Toon => ShowOutput.Toon(state, lessons),
            _ => ShowOutput.Human(state, lessons),
        });

        return ShowOutput.ExitCode(state);
    }
}
