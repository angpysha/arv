namespace Arv.Core.Reviews;

// Domain records (data-model "Стан для show", docs/plan.md §4.1). Positional records only:
// init-only properties, no polymorphism, so 003 can serialize them with source-generated JSON.
// Timestamps are UtcTimestamp strings as stored in the database.

/// <summary>A review: one branch against one target.</summary>
public sealed record Review(
    ReviewId Id,
    string Branch,
    string TargetBranch,
    ReviewKind Kind,
    string? Feature,
    ReviewStatus Status,
    string CreatedAt);

/// <summary>A round of a review: a snapshot (tree) against a base commit.</summary>
public sealed record Round(
    ReviewId ReviewId,
    int Number,
    string BaseSha,
    string HeadSha,
    string TreeHash,
    string Summary,
    Verdict Verdict,
    string? VerdictNote,
    string CreatedAt);

/// <summary>A thread anchored to lines of one side of a file in the round it was created in.</summary>
public sealed record ReviewThread(
    ThreadId Id,
    ReviewId ReviewId,
    int RoundNumber,
    string File,
    Side Side,
    int LineStart,
    int LineEnd,
    ThreadType Type,
    ThreadStatus Status,
    bool IsLesson);

/// <summary>A comment in a thread; <see cref="RoundNumber"/> is the review's last round when it was written.</summary>
public sealed record Comment(
    long Id,
    ThreadId ThreadId,
    int RoundNumber,
    Author Author,
    string Body,
    string CreatedAt);

/// <summary>A thread with its comments ordered by id; the first comment is the thread body.</summary>
public sealed record ThreadView(ReviewThread Thread, IReadOnlyList<Comment> Comments);

/// <summary>Full review state: rounds by ascending number, threads by id.</summary>
public sealed record ReviewState(Review Review, IReadOnlyList<Round> Rounds, IReadOnlyList<ThreadView> Threads);

/// <summary>Request for <c>ReviewService.CreateThread</c> (FR-026).</summary>
public sealed record NewThread(
    ReviewId Review,
    int Round,
    string File,
    Side Side,
    int LineStart,
    int LineEnd,
    ThreadType Type,
    string Body,
    Author Author);

/// <summary>Result of <c>ReviewService.Submit</c>.</summary>
public sealed record SubmitResult(ReviewId Review, int Round, int FilesChanged, bool Unchanged, bool CreatedReview);

/// <summary>
/// Result of <c>ReviewService.Reply</c>: the thread's review, the thread status after the operation
/// and the added comment (research R-REPLY-1).
/// </summary>
public sealed record ReplyResult(ReviewId Review, ThreadStatus ThreadStatus, Comment Comment);
