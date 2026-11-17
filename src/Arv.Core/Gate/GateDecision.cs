namespace Arv.Core.Gate;

/// <summary>
/// Outcome of a gate check (specs/006-gate-and-init/contracts/cli.md). <see cref="Reason"/> is set only
/// when the gate is closed; <see cref="Review"/> and <see cref="Round"/> when a review was found.
/// </summary>
public sealed record GateDecision(bool IsOpen, string? Review, int? Round, string? Reason, string Next)
{
    /// <summary>The gate is open for an approved review round.</summary>
    public static GateDecision Open(string review, int round) =>
        new(true, review, round, null, GateReasons.NextApproved);

    /// <summary>Nothing to gate (no gated action, foreign repository): open without a review.</summary>
    public static GateDecision Pass { get; } = new(true, null, null, null, GateReasons.NextApproved);

    /// <summary>The gate is closed.</summary>
    public static GateDecision Closed(string reason, string next, string? review = null, int? round = null) =>
        new(false, review, round, reason, next);
}
