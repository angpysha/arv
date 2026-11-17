using System.Globalization;

namespace Arv.Cli.Output;

/// <summary>
/// Final <c>next</c> texts (specs/005-agent-cli/contracts/cli.md, owner decision OQ-6). One English
/// sentence each, naming the command of the next step.
/// </summary>
public static class NextHints
{
    /// <summary>Review status is <c>closed</c>.</summary>
    public const string Closed = "Review is closed. Run arv submit to start a new review.";

    /// <summary>Verdict of the latest round is <c>approved</c>.</summary>
    public const string Approved = "Approved. Commit without changing files.";

    /// <summary>Verdict is <c>changes_requested</c> and the review has open threads.</summary>
    public const string ChangesRequested =
        "Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.";

    /// <summary>Verdict is <c>changes_requested</c>, no open threads, but a verdict note.</summary>
    public const string ChangesRequestedNote = "Address the verdict note, then run arv submit -m <summary>.";

    /// <summary>Verdict is <c>changes_requested</c> with neither open threads nor a note.</summary>
    public const string ChangesRequestedBare = "Make the requested changes, then run arv submit -m <summary>.";

    /// <summary><c>reply</c> left other open threads in the review.</summary>
    public const string ReplyRemaining = "Reply to the remaining open threads, then run arv submit -m <summary>.";

    /// <summary><c>reply</c> left no open threads in the review.</summary>
    public const string ReplyDone = "Run arv submit -m <summary> to submit the fixes.";

    /// <summary>Verdict of the latest round is <c>pending</c>; <paramref name="reviewId"/> is already formatted (<c>r_12</c>).</summary>
    public static string Pending(string reviewId)
    {
        ArgumentException.ThrowIfNullOrEmpty(reviewId);
        return $"Run arv wait {reviewId} to block until the human verdict.";
    }

    /// <summary>Verdict of the latest round is <c>pending</c>; <paramref name="reviewNumber"/> is the numeric id.</summary>
    public static string Pending(long reviewNumber) =>
        Pending("r_" + reviewNumber.ToString(CultureInfo.InvariantCulture));

    /// <summary><c>wait</c> timed out; <paramref name="reviewId"/> is already formatted.</summary>
    public static string WaitTimeout(string reviewId)
    {
        ArgumentException.ThrowIfNullOrEmpty(reviewId);
        return $"No verdict yet. Run arv wait {reviewId} again.";
    }

    /// <summary><c>submit</c> found no changes since round <paramref name="round"/>.</summary>
    public static string Unchanged(long round) =>
        $"No changes since round {round.ToString(CultureInfo.InvariantCulture)}. Edit files before submitting again.";
}
