using System.Globalization;
using Arv.Cli.Output.Toon;
using Arv.Core.Lessons;

namespace Arv.Cli.Output;

/// <summary>
/// stdout of <c>arv lesson</c> in its three forms (specs/007-lessons/contracts/cli.md). <c>propose</c> fields in
/// order: <c>thread</c>, <c>review</c>, <c>kind</c>, <c>repeats</c> (repeat only), <c>status</c>, <c>waiting</c>
/// (marked threads of the review still waiting for a proposal), <c>next</c>.
/// </summary>
public static class LessonOutput
{
    /// <summary>The <c>next</c> hint of <c>propose</c>.</summary>
    public static string ProposeNext(int waiting) =>
        waiting > 0 ? NextHints.LessonProposeRemaining : NextHints.LessonProposeDone;

    /// <summary>TOON of <c>propose</c>.</summary>
    public static string ProposeToon(LessonProposal proposal, int waiting)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var writer = new ToonWriter()
            .Field("thread", proposal.Thread.Format())
            .Field("review", proposal.Review.Format())
            .Field("kind", proposal.Kind.ToDbString());
        if (proposal.Repeats is { } repeats)
        {
            writer.Field("repeats", repeats);
        }

        return writer
            .Field("status", proposal.Status.ToDbString())
            .Field("waiting", waiting)
            .Field("next", ProposeNext(waiting))
            .ToString();
    }

    /// <summary>JSON of <c>propose</c>: one object on one line; no <c>repeats</c> key for <c>new</c>.</summary>
    public static string ProposeJson(LessonProposal proposal, int waiting)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return JsonOutput.Render(w =>
        {
            w.WriteString("thread", proposal.Thread.Format());
            w.WriteString("review", proposal.Review.Format());
            w.WriteString("kind", proposal.Kind.ToDbString());
            if (proposal.Repeats is { } repeats)
            {
                w.WriteString("repeats", repeats);
            }

            w.WriteString("status", proposal.Status.ToDbString());
            w.WriteNumber("waiting", waiting);
            w.WriteString("next", ProposeNext(waiting));
        });
    }

    /// <summary>Short human text of <c>propose</c>.</summary>
    public static string ProposeHuman(LessonProposal proposal, int waiting)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var where = proposal.Thread.Format() + " of " + proposal.Review.Format();
        var first = proposal.Repeats is { } repeats
            ? "Proposed " + where + " as a repeat of " + repeats + "; waiting for the human. "
            : "Proposed a lesson for " + where + "; waiting for the human. ";
        return first + Waiting(waiting) + "\nNext: " + ProposeNext(waiting) + "\n";
    }

    private static readonly string[] ListFields = ["id", "count", "title", "file"];

    /// <summary>TOON of <c>list</c>: the <c>lessons</c> table, <c>skipped</c> only when non-empty, <c>next</c>.</summary>
    public static string ListToon(LessonCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var rows = catalog.Lessons
            .Select(l => (IReadOnlyList<ToonCell>)[l.Id, l.Count, l.Title, l.RelativePath])
            .ToList();
        var writer = new ToonWriter().Table("lessons", ListFields, rows);
        if (catalog.Skipped.Count > 0)
        {
            var skipped = new ToonArray();
            foreach (var path in catalog.Skipped)
            {
                skipped.Add(ToonValue.From(path));
            }

            writer.Field("skipped", skipped);
        }

        return writer.Field("next", NextHints.LessonList).ToString();
    }

    /// <summary>JSON of <c>list</c>: one object on one line; <c>skipped</c> only when non-empty.</summary>
    public static string ListJson(LessonCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return JsonOutput.Render(w =>
        {
            w.WriteStartArray("lessons");
            foreach (var l in catalog.Lessons)
            {
                w.WriteStartObject();
                w.WriteString("id", l.Id);
                w.WriteNumber("count", l.Count);
                w.WriteString("title", l.Title);
                w.WriteString("file", l.RelativePath);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            if (catalog.Skipped.Count > 0)
            {
                w.WriteStartArray("skipped");
                foreach (var path in catalog.Skipped)
                {
                    w.WriteStringValue(path);
                }

                w.WriteEndArray();
            }

            w.WriteString("next", NextHints.LessonList);
        });
    }

    /// <summary>Human text of <c>list</c>: counts right-aligned, ids padded to the longest one.</summary>
    public static string ListHuman(LessonCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var sb = new System.Text.StringBuilder();
        if (catalog.Lessons.Count == 0)
        {
            sb.Append("No lessons yet.\n");
        }
        else
        {
            sb.Append(catalog.Lessons.Count == 1
                ? "1 lesson:\n"
                : catalog.Lessons.Count.ToString(CultureInfo.InvariantCulture) + " lessons:\n");
            var countWidth = Math.Max(4, catalog.Lessons.Max(l => l.Count.ToString(CultureInfo.InvariantCulture).Length + 1));
            var idWidth = catalog.Lessons.Max(l => l.Id.Length);
            foreach (var l in catalog.Lessons)
            {
                sb.Append(l.Count.ToString(CultureInfo.InvariantCulture).PadLeft(countWidth))
                    .Append("  ")
                    .Append(l.Id.PadRight(idWidth))
                    .Append("  ")
                    .Append(l.Title)
                    .Append('\n');
            }
        }

        if (catalog.Skipped.Count > 0)
        {
            sb.Append("Skipped (cannot read): ").Append(string.Join(", ", catalog.Skipped)).Append('\n');
        }

        return sb.Append("Next: ").Append(NextHints.LessonList).Append('\n').ToString();
    }

    private static string Waiting(int waiting) => waiting switch
    {
        0 => "No marked threads need a proposal.",
        1 => "1 marked thread still needs a proposal.",
        _ => waiting.ToString(CultureInfo.InvariantCulture) + " marked threads still need a proposal.",
    };
}
