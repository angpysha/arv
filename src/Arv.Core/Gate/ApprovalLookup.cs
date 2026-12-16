using Arv.Core.Reviews;
using Arv.Core.Storage;

namespace Arv.Core.Gate;

/// <summary>
/// The review state the gate compares against (data-model <c>ApprovedState</c>): the branch's review
/// as <see cref="ReviewService.FindForBranch"/> picks it, with its latest round.
/// </summary>
/// <param name="Tree">Snapshot tree of the latest round (without <c>.arv/</c>).</param>
/// <param name="Status">Status of the review.</param>
/// <param name="Verdict">Verdict of the latest round.</param>
/// <param name="Branch">Branch the review belongs to.</param>
/// <param name="BaseSha">Base commit of the latest round (merge base with the target branch).</param>
public sealed record ApprovedState(ReviewId Review, int Round, string Tree, ReviewStatus Status, Verdict Verdict, string Branch, string BaseSha);

/// <summary>
/// Reads the branch's review without creating anything (plan «Ключові рішення» 4): without
/// <c>.arv/arv.db</c> there is no review and neither <c>.arv/</c> nor the database is created.
/// </summary>
public static class ApprovalLookup
{
    /// <summary>
    /// State of <paramref name="branch"/>'s review and its latest round, whether approved or not (the
    /// caller decides); <c>null</c> when <c>.arv/arv.db</c> does not exist or the branch has no review.
    /// </summary>
    /// <remarks>
    /// When the database exists it is opened with <see cref="ArvStore.Open(RepoInfo)"/>, which may
    /// recreate a missing <c>.arv/.gitignore</c> and apply pending migrations.
    /// </remarks>
    /// <exception cref="ArvException">The database exists but cannot be opened (e.g. it is not SQLite).</exception>
    public static ApprovedState? Find(RepoInfo repo, Git git, string branch)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(branch);

        var database = Path.Combine(repo.Root, ArvStore.DirectoryName, ArvStore.DatabaseFileName);
        if (!File.Exists(database))
        {
            return null;
        }

        using var store = ArvStore.Open(repo);
        var state = new ReviewService(repo, store, git).FindForBranch(branch);
        if (state is null || state.Rounds.Count == 0)
        {
            return null;
        }

        var round = state.Rounds[^1];
        return new ApprovedState(state.Review.Id, round.Number, round.TreeHash, state.Review.Status, round.Verdict, state.Review.Branch, round.BaseSha);
    }
}
