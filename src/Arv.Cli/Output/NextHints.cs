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

    /// <summary>Approved, and marked threads wait for lesson proposals (007 contracts/cli.md).</summary>
    public const string ApprovedWithLessons =
        "Approved. Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then commit without changing files.";

    /// <summary><c>lesson propose</c> left other marked threads waiting for a proposal.</summary>
    public const string LessonProposeRemaining =
        "Propose the remaining lessons with arv lesson propose <thread> --title <title> -m <text>.";

    /// <summary><c>lesson propose</c> left no marked threads waiting.</summary>
    public const string LessonProposeDone = "The human approves lessons in the UI. Continue with the review.";

    /// <summary><c>lesson list</c>.</summary>
    public const string LessonList = "When a marked thread repeats a lesson, run arv lesson propose <thread> --repeats <id>.";

    /// <summary>Pending verdict, and marked threads wait for lesson proposals; <paramref name="reviewId"/> is formatted.</summary>
    public static string PendingWithLessons(string reviewId)
    {
        ArgumentException.ThrowIfNullOrEmpty(reviewId);
        return $"Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then run arv wait {reviewId}.";
    }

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
