using System.Globalization;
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

    private static string Waiting(int waiting) => waiting switch
    {
        0 => "No marked threads need a proposal.",
        1 => "1 marked thread still needs a proposal.",
        _ => waiting.ToString(CultureInfo.InvariantCulture) + " marked threads still need a proposal.",
    };
}
