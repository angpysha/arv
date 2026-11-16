using System.Globalization;
using System.Text;
using Arv.Core;
using Arv.Core.Reviews;

namespace Arv.Cli.Output;

/// <summary>
/// stdout of <c>arv show</c> in its three forms (contracts/cli.md "arv show", docs/plan.md §4.3,
/// FR-035, FR-035a). Only <c>open</c> threads are listed, by id; <c>round</c>, <c>verdict</c> and
/// <c>summary</c> come from the latest round; <c>body</c> is the thread's first comment.
/// </summary>
public static class ShowOutput
{
    private static readonly string[] ThreadFields = ["id", "type", "file", "lines", "status", "body"];

    /// <summary>The latest round of <paramref name="state"/>; a review without rounds is corrupted data.</summary>
    public static Round LatestRound(ReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Rounds.Count > 0
            ? state.Rounds[^1]
            : throw new ArvException($"corrupted data: review {state.Review.Id.Format()} has no rounds");
    }

    /// <summary>The <c>next</c> hint: closed takes precedence, then the latest round's verdict.</summary>
    public static string Next(ReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Review.Status == ReviewStatus.Closed)
        {
            return NextHints.Closed;
        }

        return LatestRound(state).Verdict switch
        {
            Verdict.Approved => NextHints.Approved,
            Verdict.ChangesRequested => NextHints.ChangesRequested,
            _ => NextHints.Pending(state.Review.Id.Format()),
        };
    }

    /// <summary>Open threads by id (the state already orders threads by id).</summary>
    public static IReadOnlyList<ThreadView> OpenThreads(ReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Threads.Where(t => t.Thread.Status == ThreadStatus.Open).ToList();
    }

    /// <summary>TOON (form of §4.3); <c>lines</c> is a bare number for one line, <c>N-M</c> otherwise.</summary>
    public static string Toon(ReviewState state)
    {
        var round = LatestRound(state);
        var rows = new List<IReadOnlyList<ToonCell>>();
        foreach (var view in OpenThreads(state))
        {
            var t = view.Thread;
            rows.Add(
            [
                t.Id.Format(),
                t.Type.ToDbString(),
                t.File,
                t.LineStart == t.LineEnd ? ToonCell.FromInt64(t.LineStart) : ToonCell.FromString(Lines(t)),
                t.Status.ToDbString(),
                Body(view),
            ]);
        }

        return new ToonWriter()
            .Field("review", state.Review.Id.Format())
            .Field("round", round.Number)
            .Field("verdict", round.Verdict.ToDbString())
            .Field("summary", round.Summary)
            .Table("threads", ThreadFields, rows)
            .Field("next", Next(state))
            .ToString();
    }

    /// <summary>JSON: the same fields; <c>threads</c> is an array of objects (possibly empty), <c>lines</c> always a string.</summary>
    public static string Json(ReviewState state)
    {
        var round = LatestRound(state);
        var threads = OpenThreads(state);
        return JsonOutput.Render(w =>
        {
            w.WriteString("review", state.Review.Id.Format());
            w.WriteNumber("round", round.Number);
            w.WriteString("verdict", round.Verdict.ToDbString());
            w.WriteString("summary", round.Summary);
            w.WriteStartArray("threads");
            foreach (var view in threads)
            {
                var t = view.Thread;
                w.WriteStartObject();
                w.WriteString("id", t.Id.Format());
                w.WriteString("type", t.Type.ToDbString());
                w.WriteString("file", t.File);
                w.WriteString("lines", Lines(t));
                w.WriteString("status", t.Status.ToDbString());
                w.WriteString("body", Body(view));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteString("next", Next(state));
        });
    }

    /// <summary>Short human text for a terminal; a thread body is shown by its first line only.</summary>
    public static string Human(ReviewState state)
    {
        var round = LatestRound(state);
        var threads = OpenThreads(state);
        var sb = new StringBuilder();
        sb.Append(state.Review.Id.Format()).Append(" round ").Append(round.Number.ToString(CultureInfo.InvariantCulture))
            .Append(": ").Append(round.Verdict.ToDbString()).Append('\n');
        sb.Append("Summary: ").Append(round.Summary).Append('\n');
        if (threads.Count == 0)
        {
            sb.Append("Open threads: none\n");
        }
        else
        {
            sb.Append("Open threads (").Append(threads.Count.ToString(CultureInfo.InvariantCulture)).Append("):\n");
            var typeWidth = threads.Max(v => v.Thread.Type.ToDbString().Length);
            foreach (var view in threads)
            {
                var t = view.Thread;
                sb.Append("  ").Append(t.Id.Format())
                    .Append(' ').Append(t.Type.ToDbString().PadRight(typeWidth))
                    .Append(' ').Append(t.File).Append(':').Append(Lines(t))
                    .Append("  ").Append(FirstLine(Body(view))).Append('\n');
            }
        }

        sb.Append("Next: ").Append(Next(state)).Append('\n');
        return sb.ToString();
    }

    /// <summary><c>N</c> when the thread covers one line, otherwise <c>N-M</c>.</summary>
    private static string Lines(ReviewThread t) =>
        t.LineStart == t.LineEnd
            ? t.LineStart.ToString(CultureInfo.InvariantCulture)
            : t.LineStart.ToString(CultureInfo.InvariantCulture) + "-" + t.LineEnd.ToString(CultureInfo.InvariantCulture);

    /// <summary>The first comment; a thread is created together with it, so it always exists.</summary>
    private static string Body(ThreadView view) =>
        view.Comments.Count > 0
            ? view.Comments[0].Body
            : throw new ArvException($"corrupted data: thread {view.Thread.Id.Format()} has no comments");

    private static string FirstLine(string text)
    {
        var end = text.IndexOf('\n', StringComparison.Ordinal);
        var line = end < 0 ? text : text[..end];
        return line.TrimEnd('\r');
    }
}
