using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Core;

namespace Arv.Cli.Commands;

/// <summary>
/// Lists every review of the repository (specs/010-mcp/contracts/mcp.md "<c>reviews</c>"). Reached only
/// through the MCP tool <c>reviews</c>: it is deliberately not in <see cref="CommandRegistry"/>, so the CLI
/// surface of 002/005/006 is unchanged. There is no human format; anything but JSON prints TOON.
/// </summary>
internal sealed class ReviewsCommand : ICommand
{
    private const string Usage =
        "Usage: arv reviews\n"
        + "\n"
        + "Lists all reviews with branch, target, status, latest round, verdict and open thread count.\n"
        + "\n"
        + "Exit codes: 0 ok, 1 error.\n";

    private static readonly string[] Flags = ["--help", "-h"];

    public string Name => "reviews";

    public string Summary => "List all reviews of the repository";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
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

        var reviews = ReviewLookup.Service(ctx).List();
        ctx.Out.Write(ctx.Format == OutputFormat.Json ? ReviewsOutput.Json(reviews) : ReviewsOutput.Toon(reviews));
        return Dispatcher.ExitOk;
    }
}
