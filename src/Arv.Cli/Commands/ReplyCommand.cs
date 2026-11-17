using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Reviews;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv reply &lt;thread-id&gt; -m &lt;text&gt; [--fixed]</c> (005 contracts/cli.md "arv reply"): adds an
/// <c>agent</c> comment to a thread and, with <c>--fixed</c>, resolves it in the same transaction.
/// Errors are <see cref="ArvException"/>s, which the dispatcher prints as <c>arv: &lt;message&gt;</c>
/// with exit code 1.
/// </summary>
public sealed class ReplyCommand : ICommand
{
    private const string Usage =
        "Usage: arv reply <thread-id> -m <text> [--fixed]\n"
        + "\n"
        + "Answers a review thread as the agent.\n"
        + "\n"
        + "Options:\n"
        + "  -m, --message <text>    reply text (required)\n"
        + "  --fixed                 also mark the thread resolved\n";

    private static readonly string[] Flags = ["--help", "-h", "--fixed"];
    private static readonly string[] Options = ["-m", "--message"];

    public string Name => "reply";

    public string Summary => "Reply to a review thread";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // Arguments, the id and the text are checked before ctx.Repo / ctx.Store, which create .arv/.
        var args = ArgReader.Parse(Name, ctx.Args, Flags, Options);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return ExitCodes.Ok;
        }

        if (args.Positionals.Count == 0)
        {
            throw new ArvException($"missing thread id. Run 'arv {Name} --help'.");
        }

        if (args.Positionals.Count > 1)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[1]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        var idText = args.Positionals[0];
        if (!ThreadId.TryParse(idText, out var thread))
        {
            throw new ArvException($"invalid thread id '{idText}' (expected t<number>).");
        }

        var shortMessage = args.Get("-m");
        var longMessage = args.Get("--message");
        if (shortMessage is not null && longMessage is not null)
        {
            throw new ArvException("option '--message' specified more than once.");
        }

        var text = shortMessage ?? longMessage ?? throw new ArvException("option '--message' is required.");
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArvException("reply text must not be empty.");
        }

        var fixedRequested = args.Has("--fixed");
        var service = new ReviewService(ctx.Repo, ctx.Store, ctx.Git);
        var result = service.Reply(thread, Author.Agent, text, fixedRequested);
        var open = service.Get(result.Review).Threads.Count(t => t.Thread.Status == ThreadStatus.Open);

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => ReplyOutput.Json(result, open),
            OutputFormat.Toon => ReplyOutput.Toon(result, open),
            _ => ReplyOutput.Human(result, open, fixedRequested),
        });
        return ExitCodes.Ok;
    }
}
