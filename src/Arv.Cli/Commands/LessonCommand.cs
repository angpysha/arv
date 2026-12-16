using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Lessons;
using Arv.Core.Reviews;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv lesson &lt;subcommand&gt;</c> (specs/007-lessons/contracts/cli.md, research R-CLI-1). The first argument
/// selects the subcommand; the rest is parsed per subcommand. <c>propose</c> records a lesson proposal of the
/// agent for a marked thread. Arguments, ids and texts are checked before <see cref="CommandContext.Store"/>,
/// so a bad call never creates <c>.arv/</c>. Errors are <see cref="ArvException"/>s (exit code 1).
/// </summary>
public sealed class LessonCommand : ICommand
{
    private const string Usage =
        "Usage: arv lesson <subcommand>\n"
        + "\n"
        + "Lessons from threads the human marked as lessons.\n"
        + "\n"
        + "Subcommands:\n"
        + "  list       list approved lessons with their repeat counts\n"
        + "  propose    propose the wording of a lesson for a marked thread\n"
        + "\n"
        + "Run 'arv lesson <subcommand> --help' for details.\n";

    private const string ProposeUsage =
        "Usage: arv lesson propose <thread-id> --title <title> -m <text>\n"
        + "       arv lesson propose <thread-id> --repeats <lesson-id>\n"
        + "\n"
        + "Proposes a lesson for a thread the human marked as a lesson; the human approves it in the UI.\n"
        + "\n"
        + "Options:\n"
        + "  --title <title>         lesson title, one line of 1 to 120 characters\n"
        + "  -m, --message <text>    lesson text, 1 to 4000 characters\n"
        + "  --repeats <lesson-id>   the thread repeats an existing lesson (see arv lesson list)\n";

    private const string ListUsage =
        "Usage: arv lesson list\n"
        + "\n"
        + "Lists approved lessons in .arv/lessons/, most repeated first.\n";

    private static readonly string[] HelpFlags = ["--help", "-h"];
    private static readonly string[] ProposeOptions = ["--title", "-m", "--message", "--repeats"];

    public string Name => "lesson";

    public string Summary => "Propose lessons from marked threads";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Args.Count == 0)
        {
            throw new ArvException($"missing subcommand. Run 'arv {Name} --help'.");
        }

        var sub = ctx.Args[0];
        var rest = ctx.Args.Skip(1).ToArray();
        if (IsHelp(sub))
        {
            ArgReader.Parse(Name, rest, HelpFlags, []);
            ctx.Out.Write(Usage);
            return ExitCodes.Ok;
        }

        return sub switch
        {
            "list" => List(ctx, rest),
            "propose" => Propose(ctx, rest),
            _ => throw new ArvException($"unknown subcommand '{sub}' for '{Name}'. Run 'arv {Name} --help'."),
        };
    }

    private int Propose(CommandContext ctx, IReadOnlyList<string> rawArgs)
    {
        const string command = "lesson propose";
        var args = ArgReader.Parse(command, rawArgs, HelpFlags, ProposeOptions);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(ProposeUsage);
            return ExitCodes.Ok;
        }

        if (args.Positionals.Count == 0)
        {
            throw new ArvException($"missing thread id. Run 'arv {command} --help'.");
        }

        var idText = args.Positionals[0];
        if (!ThreadId.TryParse(idText, out var thread))
        {
            throw new ArvException($"invalid thread id '{idText}' (expected t<number>).");
        }

        if (args.Positionals.Count > 1)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[1]}' for '{command}'. Run 'arv {command} --help'.");
        }

        var shortMessage = args.Get("-m");
        var longMessage = args.Get("--message");
        if (shortMessage is not null && longMessage is not null)
        {
            throw new ArvException("option '--message' specified more than once.");
        }

        var title = args.Get("--title");
        var text = shortMessage ?? longMessage;
        var repeats = args.Get("--repeats");
        if (repeats is not null && (title is not null || text is not null))
        {
            throw new ArvException("--repeats cannot be combined with --title or -m.");
        }

        if (repeats is null && title is null && text is null)
        {
            throw new ArvException("give --title and -m for a new lesson, or --repeats <lesson-id>.");
        }

        if (repeats is null && (title is null || text is null))
        {
            throw new ArvException("a new lesson needs both --title and -m.");
        }

        // Text and id limits need neither the store nor the files.
        if (repeats is not null)
        {
            LessonText.ValidateLessonId(repeats);
        }
        else
        {
            LessonText.NormalizeTitle(title);
            LessonText.NormalizeBody(text);
        }

        var service = new LessonService(ctx.Repo, ctx.Store);
        var proposal = repeats is not null
            ? service.ProposeRepeat(thread, Author.Agent, repeats)
            : service.Propose(thread, Author.Agent, title!, text!);
        var waiting = service.Requests(proposal.Review).Count;

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => LessonOutput.ProposeJson(proposal, waiting),
            OutputFormat.Toon => LessonOutput.ProposeToon(proposal, waiting),
            _ => LessonOutput.ProposeHuman(proposal, waiting),
        });
        return ExitCodes.Ok;
    }

    /// <summary>Reads only the lesson files: the store is never opened and <c>.arv/</c> is never created.</summary>
    private static int List(CommandContext ctx, IReadOnlyList<string> rawArgs)
    {
        const string command = "lesson list";
        var args = ArgReader.Parse(command, rawArgs, HelpFlags, []);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(ListUsage);
            return ExitCodes.Ok;
        }

        if (args.Positionals.Count > 0)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[0]}' for '{command}'. Run 'arv {command} --help'.");
        }

        var catalog = new LessonDirectory(ctx.Repo.Root).List();
        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => LessonOutput.ListJson(catalog),
            OutputFormat.Toon => LessonOutput.ListToon(catalog),
            _ => LessonOutput.ListHuman(catalog),
        });
        return ExitCodes.Ok;
    }

    private static bool IsHelp(string arg) =>
        string.Equals(arg, "--help", StringComparison.Ordinal) || string.Equals(arg, "-h", StringComparison.Ordinal);
}
