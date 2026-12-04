using Arv.Core.Repo;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Lessons;

/// <summary>
/// Lesson proposals of marked threads and the lesson files of a work tree (specs/007-lessons/data-model.md
/// "LessonService"). Like <see cref="ReviewService"/>, every operation opens its own connection and every
/// write runs in one <c>BEGIN IMMEDIATE</c> transaction; a rejected operation leaves the database unchanged.
/// </summary>
public sealed class LessonService
{
    private readonly ArvStore store;
    private readonly LessonDirectory directory;
    private readonly TimeProvider time;

    public LessonService(RepoInfo repo, ArvStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(store);
        this.store = store;
        directory = new LessonDirectory(repo.Root);
        this.time = time ?? TimeProvider.System;
    }

    // ---- propose (FR-001…FR-004) ----------------------------------------------------------------

    /// <summary>
    /// Records a <c>new</c> proposal for <paramref name="thread"/>; an earlier <c>pending</c> one becomes
    /// <c>superseded</c> in the same transaction (FR-003).
    /// </summary>
    /// <exception cref="ReviewException">
    /// NotFound: no such thread. Conflict: its review is closed. Invalid: the thread is not marked, its lesson is
    /// already approved, or the title or text is out of limits.
    /// </exception>
    public LessonProposal Propose(ThreadId thread, Author author, string title, string body)
    {
        var normalizedTitle = LessonText.NormalizeTitle(title);
        var normalizedBody = LessonText.NormalizeBody(body);
        EnsureAuthor(author);
        return InProposalTransaction(thread, connection => Insert(
            connection, thread, author, LessonProposalKind.New, normalizedTitle, normalizedBody, repeats: null));
    }

    /// <summary>
    /// Records a <c>repeat</c> proposal of lesson <paramref name="lessonId"/>, which must exist and parse.
    /// </summary>
    /// <exception cref="ReviewException">
    /// As <see cref="Propose"/>; Invalid also for a malformed id and a lesson that is missing or cannot be read.
    /// </exception>
    public LessonProposal ProposeRepeat(ThreadId thread, Author author, string lessonId)
    {
        var id = LessonText.ValidateLessonId(lessonId);
        EnsureAuthor(author);
        return InProposalTransaction(thread, connection =>
        {
            EnsureReadable(id);
            return Insert(connection, thread, author, LessonProposalKind.Repeat, title: null, body: null, repeats: id);
        });
    }

    // ---- read ------------------------------------------------------------------------------

    /// <summary>
    /// Marked threads of <paramref name="review"/> that wait for a proposal (FR-002), by thread id, each with the
    /// note of its last rejected proposal. A closed review asks for none.
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such review.</exception>
    public IReadOnlyList<LessonRequest> Requests(ReviewId review)
    {
        using var connection = store.OpenConnection();
        return InRead(connection, () =>
        {
            var owner = ReviewRepository.FindReview(connection, review)
                ?? throw new ReviewException(ReviewErrorKind.NotFound, $"review {review.Format()} not found.");
            if (owner.Status == ReviewStatus.Closed)
            {
                return [];
            }

            var proposals = LessonRepository.ListForReview(connection, review);
            var result = new List<LessonRequest>();
            foreach (var view in ReviewRepository.ListThreadViews(connection, review))
            {
                if (!view.Thread.IsLesson)
                {
                    continue;
                }

                var own = proposals.Where(p => p.Thread == view.Thread.Id).ToList();
                if (own.Any(p => p.Status is LessonProposalStatus.Pending or LessonProposalStatus.Approved))
                {
                    continue;
                }

                var note = own.LastOrDefault(p => p.Status == LessonProposalStatus.Rejected)?.Note;
                result.Add(new LessonRequest(view, note));
            }

            return (IReadOnlyList<LessonRequest>)result;
        });
    }

    /// <summary>
    /// The current proposal of each thread of <paramref name="review"/> that has any (FR-019): <c>pending</c>,
    /// else <c>approved</c>, else the newest of the rest.
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such review.</exception>
    public IReadOnlyDictionary<ThreadId, LessonProposal> Current(ReviewId review)
    {
        using var connection = store.OpenConnection();
        return InRead(connection, () =>
        {
            _ = ReviewRepository.FindReview(connection, review)
                ?? throw new ReviewException(ReviewErrorKind.NotFound, $"review {review.Format()} not found.");
            return CurrentOf(LessonRepository.ListForReview(connection, review));
        });
    }

    /// <summary>Picks the current proposal per thread from proposals ordered by id.</summary>
    internal static IReadOnlyDictionary<ThreadId, LessonProposal> CurrentOf(IEnumerable<LessonProposal> proposals)
    {
        var result = new Dictionary<ThreadId, LessonProposal>();
        foreach (var p in proposals)
        {
            if (!result.TryGetValue(p.Thread, out var current) || Rank(p) >= Rank(current))
            {
                result[p.Thread] = p;
            }
        }

        return result;

        static int Rank(LessonProposal p) => p.Status switch
        {
            LessonProposalStatus.Pending => 2,
            LessonProposalStatus.Approved => 1,
            _ => 0,
        };
    }

    // ---- internals -------------------------------------------------------------------------

    /// <summary>
    /// Runs <paramref name="action"/> under <c>BEGIN IMMEDIATE</c> after the checks every new proposal needs:
    /// the thread exists, its review is not closed, it is marked, and it has no approved proposal.
    /// </summary>
    private T InProposalTransaction<T>(ThreadId thread, Func<SqliteConnection, T> action)
    {
        using var connection = store.OpenConnection();
        ReviewRepository.BeginImmediate(connection);
        try
        {
            var owner = ReviewRepository.FindThreadOwner(connection, thread)
                ?? throw new ReviewException(ReviewErrorKind.NotFound, $"thread {thread.Format()} not found.");
            if (owner.Status == ReviewStatus.Closed)
            {
                throw new ReviewException(
                    ReviewErrorKind.Conflict, $"review {owner.Review.Format()} is closed; it cannot be changed.");
            }

            var view = ReviewRepository.FindThreadView(connection, thread)
                ?? throw new ReviewException(ReviewErrorKind.NotFound, $"thread {thread.Format()} not found.");
            if (!view.Thread.IsLesson)
            {
                throw new ReviewException(
                    ReviewErrorKind.Invalid,
                    $"thread {thread.Format()} is not marked as a lesson. The human marks lessons in the UI.");
            }

            if (LessonRepository.FindByStatus(connection, thread, LessonProposalStatus.Approved) is { } approved)
            {
                throw new ReviewException(
                    ReviewErrorKind.Invalid,
                    $"the lesson of thread {thread.Format()} is already approved as {approved.Lesson}.");
            }

            var result = action(connection);
            ReviewRepository.Commit(connection);
            return result;
        }
        catch
        {
            ReviewRepository.RollbackQuietly(connection);
            throw;
        }
    }

    /// <summary>Supersedes the pending proposal of <paramref name="thread"/>, if any, and inserts a new one in the latest round.</summary>
    private LessonProposal Insert(
        SqliteConnection connection,
        ThreadId thread,
        Author author,
        LessonProposalKind kind,
        string? title,
        string? body,
        string? repeats)
    {
        var now = UtcTimestamp.Format(time.GetUtcNow());
        if (LessonRepository.FindByStatus(connection, thread, LessonProposalStatus.Pending) is { } pending)
        {
            LessonRepository.Close(connection, pending.Id, LessonProposalStatus.Superseded, note: null, now);
        }

        var owner = ReviewRepository.FindThreadOwner(connection, thread)!.Value;
        var round = ReviewRepository.FindLatestRoundKey(connection, owner.Review)
            ?? throw new ArvException($"corrupted data: review {owner.Review.Format()} has no rounds");
        LessonRepository.Insert(connection, thread, round.Id, author, kind, title, body, repeats, now);
        return LessonRepository.FindByStatus(connection, thread, LessonProposalStatus.Pending)
            ?? throw new ArvException($"corrupted data: lesson proposal of thread {thread.Format()} was not stored");
    }

    /// <summary>Invalid unless lesson <paramref name="id"/> exists and parses (contracts/cli.md error texts).</summary>
    private void EnsureReadable(string id)
    {
        if (directory.TryRead(id, out _, out var error))
        {
            return;
        }

        throw string.Equals(error, "not found", StringComparison.Ordinal)
            ? new ReviewException(ReviewErrorKind.Invalid, $"lesson '{id}' not found. Run 'arv lesson list'.")
            : new ReviewException(
                ReviewErrorKind.Invalid, $"lesson file {LessonDirectory.RelativePath(id)} cannot be read: {error}.");
    }

    private static void EnsureAuthor(Author author)
    {
        if (author is not (Author.Human or Author.Agent))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "author must be 'human' or 'agent'.");
        }
    }

    private static T InRead<T>(SqliteConnection connection, Func<T> read)
    {
        ReviewRepository.BeginRead(connection);
        try
        {
            var result = read();
            ReviewRepository.Commit(connection);
            return result;
        }
        catch
        {
            ReviewRepository.RollbackQuietly(connection);
            throw;
        }
    }
}
