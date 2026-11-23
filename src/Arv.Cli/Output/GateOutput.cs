using System.Globalization;
using System.Text;
using Arv.Core.Gate;

namespace Arv.Cli.Output;

/// <summary>
/// stdout of <c>arv gate</c> without a mode flag (specs/006-gate-and-init/contracts/cli.md
/// "Без прапорця"): <c>gate</c>, <c>review</c>/<c>round</c> when a review was found, <c>reason</c>
/// only when closed, and <c>next</c>.
/// </summary>
public static class GateOutput
{
    public const string Open = "open";
    public const string Closed = "closed";

    /// <summary>TOON: absent fields are omitted.</summary>
    public static string Toon(GateDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        var writer = new ToonWriter().Field("gate", State(decision));
        if (decision.Review is not null)
        {
            writer.Field("review", decision.Review);
        }

        if (decision.Round is { } round)
        {
            writer.Field("round", round);
        }

        if (!decision.IsOpen && decision.Reason is not null)
        {
            writer.Field("reason", decision.Reason);
        }

        return writer.Field("next", decision.Next).ToString();
    }

    /// <summary>JSON: every field is present; missing ones are <c>null</c>.</summary>
    public static string Json(GateDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return JsonOutput.Render(w =>
        {
            w.WriteString("gate", State(decision));
            if (decision.Review is null)
            {
                w.WriteNull("review");
            }
            else
            {
                w.WriteString("review", decision.Review);
            }

            if (decision.Round is { } round)
            {
                w.WriteNumber("round", round);
            }
            else
            {
                w.WriteNull("round");
            }

            if (!decision.IsOpen && decision.Reason is not null)
            {
                w.WriteString("reason", decision.Reason);
            }
            else
            {
                w.WriteNull("reason");
            }

            w.WriteString("next", decision.Next);
        });
    }

    /// <summary>Human: <c>Gate open: r_N round M is approved.</c> or <c>Gate closed: &lt;reason&gt;</c>, then <c>Next: …</c>.</summary>
    public static string Human(GateDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        var sb = new StringBuilder();
        if (decision.IsOpen)
        {
            sb.Append("Gate open");
            if (decision.Review is not null && decision.Round is { } round)
            {
                sb.Append(": ").Append(decision.Review).Append(" round ")
                    .Append(round.ToString(CultureInfo.InvariantCulture)).Append(" is approved.");
            }
            else
            {
                sb.Append('.');
            }
        }
        else
        {
            sb.Append("Gate closed: ").Append(decision.Reason);
        }

        sb.Append('\n').Append("Next: ").Append(decision.Next).Append('\n');
        return sb.ToString();
    }

    private static string State(GateDecision decision) => decision.IsOpen ? Open : Closed;
}
