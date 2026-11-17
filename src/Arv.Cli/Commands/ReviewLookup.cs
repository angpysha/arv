using Arv.Cli.Cli;
using Arv.Core;
using Arv.Core.Repo;
using Arv.Core.Reviews;

namespace Arv.Cli.Commands;

/// <summary>
/// Finds the review a command acts on (002 contracts/cli.md "arv show"): with an id, exactly that
/// review; without one, the current branch's <c>open</c>/<c>approved</c> review, else the latest.
/// Shared by <c>show</c> and <c>wait</c>, so both report the same errors.
/// </summary>
internal static class ReviewLookup
{
    internal const string DetachedHead = "HEAD is detached; pass a review id.";

    /// <summary>
    /// Parses <paramref name="idText"/> without touching the store (so a bad id never creates
    /// <c>.arv/</c>); <c>null</c> means "the current branch".
    /// </summary>
    public static ReviewId? ParseId(string? idText)
    {
        if (idText is null)
        {
            return null;
        }

        return ReviewId.TryParse(idText, out var id)
            ? id
            : throw new ArvException($"invalid review id '{idText}' (expected r_<number>).");
    }

    /// <summary>
    /// Loads the review: <paramref name="id"/> when given, otherwise the current branch's. HEAD is read
    /// before <see cref="CommandContext.Store"/> is touched, so a detached HEAD never creates <c>.arv/</c>.
    /// </summary>
    public static ReviewState Resolve(CommandContext ctx, ReviewId? id)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (id is { } explicitId)
        {
            return Service(ctx).Get(explicitId);
        }

        var branch = CurrentBranch(ctx);
        return Service(ctx).FindForBranch(branch)
            ?? throw new ArvException($"no review for branch '{branch}'. Run arv submit -m <summary>.");
    }

    /// <summary>A service over the context's repository, store and git (opens the store).</summary>
    public static ReviewService Service(CommandContext ctx) => new(ctx.Repo, ctx.Store, ctx.Git);

    /// <summary>The checked-out branch; a detached HEAD gets the "pass a review id" text instead of the submit one.</summary>
    private static string CurrentBranch(CommandContext ctx)
    {
        try
        {
            return RepoState.GetHead(ctx.Repo, ctx.Git).Branch;
        }
        catch (ArvException ex) when (string.Equals(ex.Message, RepoState.DetachedHead, StringComparison.Ordinal))
        {
            throw new ArvException(DetachedHead, ex);
        }
    }
}
