using System.Globalization;
using Arv.Core.Reviews;

namespace Arv.Cli.Output;

/// <summary>
/// stdout of <c>arv reply</c> in its three forms (005 contracts/cli.md "arv reply", data-model.md
/// "Стан для reply"). Fields in order: <c>thread</c>, <c>review</c>, <c>status</c> (thread status after
/// the operation), <c>open</c> (open threads of the review after the operation), <c>next</c>.
/// </summary>
public static class ReplyOutput
{
    /// <summary>The <c>next</c> hint: other open threads remain, or none are left.</summary>
    public static string Next(int open) => open > 0 ? NextHints.ReplyRemaining : NextHints.ReplyDone;

    /// <summary>TOON.</summary>
    public static string Toon(ReplyResult result, int open)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new ToonWriter()
            .Field("thread", result.Comment.ThreadId.Format())
            .Field("review", result.Review.Format())
            .Field("status", result.ThreadStatus.ToDbString())
            .Field("open", open)
            .Field("next", Next(open))
            .ToString();
    }

    /// <summary>JSON: one object on one line.</summary>
    public static string Json(ReplyResult result, int open)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonOutput.Render(w =>
        {
            w.WriteString("thread", result.Comment.ThreadId.Format());
            w.WriteString("review", result.Review.Format());
            w.WriteString("status", result.ThreadStatus.ToDbString());
            w.WriteNumber("open", open);
            w.WriteString("next", Next(open));
        });
    }

    /// <summary>
    /// Short human text for a terminal; the "; thread resolved" clause appears when
    /// <paramref name="fixedRequested"/> (<c>--fixed</c>) was given.
    /// </summary>
    public static string Human(ReplyResult result, int open, bool fixedRequested)
    {
        ArgumentNullException.ThrowIfNull(result);
        var first = "Replied in " + result.Comment.ThreadId.Format() + " of " + result.Review.Format()
            + (fixedRequested ? "; thread resolved. " : ". ")
            + OpenLeft(open);
        return first + "\nNext: " + Next(open) + "\n";
    }

    private static string OpenLeft(int open) => open switch
    {
        0 => "No open threads left.",
        1 => "1 open thread left.",
        _ => open.ToString(CultureInfo.InvariantCulture) + " open threads left.",
    };
}
