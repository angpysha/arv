using System.Globalization;
using System.Text;
using Arv.Core;
using Arv.Core.Lessons;
using Arv.Core.Reviews;

namespace Arv.Cli.Output;

/// <summary>
/// stdout of <c>arv show</c> and <c>arv wait</c> in its three forms (002 contracts/cli.md "arv show",
/// 005 contracts/cli.md, docs/plan.md §4.3). Only <c>open</c> threads are listed, by id; <c>round</c>,
/// <c>verdict</c>, <c>note</c> and <c>summary</c> come from the latest round; <c>note</c> appears only when
/// non-empty; <c>body</c> is the thread's first comment. <c>wait</c> on timeout passes its own <c>next</c>.
/// Marked threads waiting for a lesson proposal (007 R-SHOW-1) add a <c>lessons</c> table after <c>threads</c>
/// only when there are any, so without them the output is byte for byte as before.
/// </summary>
public static class ShowOutput
{
    private static readonly string[] ThreadFields = ["id", "type", "file", "lines", "status", "body"];
    private static readonly string[] LessonFields = ["thread", "file", "lines", "note", "body"];

    /// <summary>The latest round of <paramref name="state"/>; a review without rounds is corrupted data.</summary>
    public static Round LatestRound(ReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Rounds.Count > 0
            ? state.Rounds[^1]
            : throw new ArvException($"corrupted data: review {state.Review.Id.Format()} has no rounds");
    }

    /// <summary>
    /// The <c>next</c> hint: closed takes precedence, then the latest round's verdict;
    /// <c>changes_requested</c> depends on open threads and the verdict note (005 contracts/cli.md).
    /// </summary>
    public static string Next(ReviewState state) => Next(state, null);

    /// <summary>
    /// The <c>next</c> hint with lesson requests: <c>approved</c> and <c>pending</c> mention
    /// <c>arv lesson propose</c> when <paramref name="lessons"/> is not empty (007 contracts/cli.md).
    /// </summary>
    public static string Next(ReviewState state, IReadOnlyList<LessonRequest>? lessons)
    {
        ArgumentNullException.ThrowIfNull(state);
        var hasLessons = lessons is { Count: > 0 };
        if (state.Review.Status == ReviewStatus.Closed)
        {
            return NextHints.Closed;
        }

        var round = LatestRound(state);
        return round.Verdict switch
        {
            Verdict.Approved when hasLessons => NextHints.ApprovedWithLessons,
            Verdict.Approved => NextHints.Approved,
            Verdict.ChangesRequested when OpenThreads(state).Count > 0 => NextHints.ChangesRequested,
            Verdict.ChangesRequested when Note(round) is not null => NextHints.ChangesRequestedNote,
            Verdict.ChangesRequested => NextHints.ChangesRequestedBare,
            _ when hasLessons => NextHints.PendingWithLessons(state.Review.Id.Format()),
            _ => NextHints.Pending(state.Review.Id.Format()),
        };
    }

    /// <summary>The latest round's verdict note, or <c>null</c> when absent or blank.</summary>
    public static string? Note(Round round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return string.IsNullOrWhiteSpace(round.VerdictNote) ? null : round.VerdictNote;
    }

    /// <summary>Exit code of <c>show</c> (and of <c>wait</c> once decided): 2 for <c>changes_requested</c>, else 0.</summary>
    public static int ExitCode(ReviewState state) =>
        LatestRound(state).Verdict == Verdict.ChangesRequested ? ExitCodes.ChangesRequested : ExitCodes.Ok;

    /// <summary>Open threads by id (the state already orders threads by id).</summary>
    public static IReadOnlyList<ThreadView> OpenThreads(ReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Threads.Where(t => t.Thread.Status == ThreadStatus.Open).ToList();
    }

    /// <summary>TOON (form of §4.3); <c>lines</c> is a bare number for one line, <c>N-M</c> otherwise.</summary>
    public static string Toon(ReviewState state) => Toon(state, Next(state));

    /// <summary>TOON with lesson requests and the <c>next</c> that follows from them.</summary>
    public static string Toon(ReviewState state, IReadOnlyList<LessonRequest> lessons) =>
        Toon(state, Next(state, lessons), lessons);

    /// <summary>TOON with an explicit <c>next</c> (used by <c>wait</c> on timeout) and optional lesson requests.</summary>
    public static string Toon(ReviewState state, string next, IReadOnlyList<LessonRequest>? lessons = null)
    {
        ArgumentNullException.ThrowIfNull(next);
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

        var writer = new ToonWriter()
            .Field("review", state.Review.Id.Format())
            .Field("round", round.Number)
            .Field("verdict", round.Verdict.ToDbString());
        if (Note(round) is { } note)
        {
            writer.Field("note", note);
        }

        writer
            .Field("summary", round.Summary)
            .Table("threads", ThreadFields, rows);
        if (lessons is { Count: > 0 })
        {
            var lessonRows = new List<IReadOnlyList<ToonCell>>();
            foreach (var request in lessons)
            {
                var t = request.Thread.Thread;
                lessonRows.Add(
                [
                    t.Id.Format(),
                    t.File,
                    t.LineStart == t.LineEnd ? ToonCell.FromInt64(t.LineStart) : ToonCell.FromString(Lines(t)),
                    request.Note ?? string.Empty,
                    Body(request.Thread),
                ]);
            }

            writer.Table("lessons", LessonFields, lessonRows);
        }

        return writer
            .Field("next", next)
            .ToString();
    }

    /// <summary>JSON: the same fields; <c>threads</c> is an array of objects (possibly empty), <c>lines</c> always a string.</summary>
    public static string Json(ReviewState state) => Json(state, Next(state));

    /// <summary>JSON with lesson requests and the <c>next</c> that follows from them.</summary>
    public static string Json(ReviewState state, IReadOnlyList<LessonRequest> lessons) =>
        Json(state, Next(state, lessons), lessons);

    /// <summary>
    /// JSON with an explicit <c>next</c> and optional lesson requests; <c>lessons</c> is an array of objects
    /// (<c>note</c> a string or <c>null</c>) after <c>threads</c>, absent when empty.
    /// </summary>
    public static string Json(ReviewState state, string next, IReadOnlyList<LessonRequest>? lessons = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        var round = LatestRound(state);
        var threads = OpenThreads(state);
        return JsonOutput.Render(w =>
        {
            w.WriteString("review", state.Review.Id.Format());
            w.WriteNumber("round", round.Number);
            w.WriteString("verdict", round.Verdict.ToDbString());
            if (Note(round) is { } note)
            {
                w.WriteString("note", note);
            }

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
            if (lessons is { Count: > 0 })
            {
                w.WriteStartArray("lessons");
                foreach (var request in lessons)
                {
                    var t = request.Thread.Thread;
                    w.WriteStartObject();
                    w.WriteString("thread", t.Id.Format());
                    w.WriteString("file", t.File);
                    w.WriteString("lines", Lines(t));
                    if (request.Note is { } lessonNote)
                    {
                        w.WriteString("note", lessonNote);
                    }
                    else
                    {
                        w.WriteNull("note");
                    }

                    w.WriteString("body", Body(request.Thread));
                    w.WriteEndObject();
                }

                w.WriteEndArray();
            }

            w.WriteString("next", next);
        });
    }

    /// <summary>Short human text for a terminal; a thread body is shown by its first line only.</summary>
    public static string Human(ReviewState state) => Human(state, Next(state));

    /// <summary>Human text with lesson requests and the <c>next</c> that follows from them.</summary>
    public static string Human(ReviewState state, IReadOnlyList<LessonRequest> lessons) =>
        Human(state, Next(state, lessons), lessons);

    /// <summary>Human text with an explicit <c>next</c> and optional lesson requests (listed after the threads).</summary>
    public static string Human(ReviewState state, string next, IReadOnlyList<LessonRequest>? lessons = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        var round = LatestRound(state);
        var threads = OpenThreads(state);
        var sb = new StringBuilder();
        sb.Append(state.Review.Id.Format()).Append(" round ").Append(round.Number.ToString(CultureInfo.InvariantCulture))
            .Append(": ").Append(round.Verdict.ToDbString()).Append('\n');
        if (Note(round) is { } note)
        {
            sb.Append("Note: ").Append(FirstLine(note)).Append('\n');
        }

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

        if (lessons is { Count: > 0 })
        {
            sb.Append("Lessons to propose (").Append(lessons.Count.ToString(CultureInfo.InvariantCulture)).Append("):\n");
            foreach (var request in lessons)
            {
                var t = request.Thread.Thread;
                sb.Append("  ").Append(t.Id.Format())
                    .Append(' ').Append(t.File).Append(':').Append(Lines(t))
                    .Append("  ").Append(FirstLine(Body(request.Thread))).Append('\n');
                if (request.Note is { } rejected)
                {
                    sb.Append("      rejected: ").Append(FirstLine(rejected)).Append('\n');
                }
            }
        }

        sb.Append("Next: ").Append(next).Append('\n');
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
