using System.Globalization;

namespace Arv.Cli.Output;

/// <summary>
/// Preliminary <c>next</c> texts from contracts/cli.md (002); the final texts belong to spec 005.
/// </summary>
public static class NextHints
{
    /// <summary>Review status is <c>closed</c>.</summary>
    public const string Closed = "Review is closed. Run arv submit to start a new review.";

    /// <summary>Verdict of the latest round is <c>approved</c>.</summary>
    public const string Approved = "Approved. Commit without changing files.";

    /// <summary>Verdict of the latest round is <c>changes_requested</c>.</summary>
    public const string ChangesRequested = "Fix the open threads, then run arv submit -m <summary>.";

    /// <summary>Verdict of the latest round is <c>pending</c>; <paramref name="reviewId"/> is already formatted (<c>r_12</c>).</summary>
    public static string Pending(string reviewId)
    {
        ArgumentException.ThrowIfNullOrEmpty(reviewId);
        return $"Wait for the human verdict, then run arv show {reviewId}.";
    }

    /// <summary>Verdict of the latest round is <c>pending</c>; <paramref name="reviewNumber"/> is the numeric id.</summary>
    public static string Pending(long reviewNumber) =>
        Pending("r_" + reviewNumber.ToString(CultureInfo.InvariantCulture));

    /// <summary><c>submit</c> found no changes since round <paramref name="round"/>.</summary>
    public static string Unchanged(long round) =>
        $"No changes since round {round.ToString(CultureInfo.InvariantCulture)}. Edit files before submitting again.";
}
