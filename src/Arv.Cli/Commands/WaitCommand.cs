using System.Globalization;
using Arv.Cli.Cli;
using Arv.Cli.Output;
using Arv.Cli.Waiting;
using Arv.Core;
using Arv.Core.Lessons;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv wait [&lt;review-id&gt;] [--timeout &lt;seconds&gt;]</c> (specs/005-agent-cli contracts/cli.md): blocks
/// until the latest round has a verdict or the review is closed, then prints exactly what
/// <c>arv show</c> prints, with the same exit code. On timeout: the same form with its own
/// <c>next</c> and exit code 3.
/// </summary>
public sealed class WaitCommand : ICommand
{
    /// <summary>Default <c>--timeout</c> in seconds (owner decision OQ-4: under agent tool limits).</summary>
    public const int DefaultTimeoutSeconds = 90;

    /// <summary>Largest accepted <c>--timeout</c> (one day).</summary>
    public const int MaxTimeoutSeconds = 86_400;

    private const string Usage =
        "Usage: arv wait [<review-id>] [--timeout <seconds>]\n"
        + "\n"
        + "Blocks until the human gives a verdict on the latest round, then prints the review state\n"
        + "like arv show. Without an id, waits on the current branch's review.\n"
        + "\n"
        + "Options:\n"
        + "  --timeout <seconds>    0..86400, default 90; 0 checks once without waiting\n"
        + "\n"
        + "Exit codes: 0 approved, 2 changes requested, 3 timed out, 1 error.\n";

    private static readonly string[] Flags = ["--help", "-h"];
    private static readonly string[] Options = ["--timeout"];

    private readonly CancellationToken cancellation;

    /// <param name="cancellation">
    /// Ends a running wait (010: one instance per MCP call, cancelled by <c>notifications/cancelled</c> or the end of
    /// stdin); the CLI uses the default, which never cancels. Output and exit codes are unchanged.
    /// </param>
    public WaitCommand(CancellationToken cancellation = default)
    {
        this.cancellation = cancellation;
    }

    public string Name => "wait";

    public string Summary => "Wait for the human verdict on a review";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // Arguments, the id and the timeout are checked before ctx.Store, which creates .arv/.
        var args = ArgReader.Parse(Name, ctx.Args, Flags, Options);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return ExitCodes.Ok;
        }

        if (args.Positionals.Count > 1)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[1]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        var timeout = ParseTimeout(args.Get("--timeout"));
        var id = ReviewLookup.ParseId(args.Positionals.Count == 1 ? args.Positionals[0] : null);
        var initial = ReviewLookup.Resolve(ctx, id);
        var reviewId = initial.Review.Id;

        if (ctx.Format == OutputFormat.Human && timeout > 0 && !VerdictWaiter.IsDecided(initial))
        {
            ctx.Err.Write(
                $"Waiting for a verdict on {reviewId.Format()} (up to {timeout.ToString(CultureInfo.InvariantCulture)} s)...\n");
        }

        var waiter = new VerdictWaiter(ctx.Store, ReviewLookup.Service(ctx));
        var outcome = waiter.Wait(reviewId, initial, TimeSpan.FromSeconds(timeout), cancellation);
        var state = outcome.State;
        var lessons = new LessonService(ctx.Repo, ctx.Store).Requests(reviewId);
        var next = outcome.TimedOut ? NextHints.WaitTimeout(reviewId.Format()) : ShowOutput.Next(state, lessons);

        ctx.Out.Write(ctx.Format switch
        {
            OutputFormat.Json => ShowOutput.Json(state, next, lessons),
            OutputFormat.Toon => ShowOutput.Toon(state, next, lessons),
            _ => ShowOutput.Human(state, next, lessons),
        });

        return outcome.TimedOut ? ExitCodes.Timeout : ShowOutput.ExitCode(state);
    }

    /// <summary>Whole seconds 0..86400 (digits only, no sign or spaces); absent → the default.</summary>
    internal static int ParseTimeout(string? text)
    {
        if (text is null)
        {
            return DefaultTimeoutSeconds;
        }

        var valid = text.Length is > 0 and <= 6;
        foreach (var c in text)
        {
            valid &= char.IsAsciiDigit(c);
        }

        if (valid
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds <= MaxTimeoutSeconds)
        {
            return seconds;
        }

        throw new ArvException(
            $"invalid --timeout '{text}' (expected whole seconds from 0 to {MaxTimeoutSeconds.ToString(CultureInfo.InvariantCulture)}).");
    }
}
