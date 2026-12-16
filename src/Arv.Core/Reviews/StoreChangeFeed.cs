using Arv.Core.Lessons;
using Arv.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Reviews;

/// <summary>Kinds of store changes, in the order a single <see cref="StoreChangeFeed.Poll"/> reports them (contracts/events.md).</summary>
public enum StoreChangeKind { ReviewStatus, RoundCreated, VerdictChanged, ThreadUpdated, CommentCreated, LessonUpdated }

/// <summary>
/// One detected change. Fields that do not apply to <see cref="Kind"/> are null:
/// <see cref="Round"/> for RoundCreated / VerdictChanged; <see cref="Thread"/> for ThreadUpdated / CommentCreated;
/// <see cref="Comment"/> for CommentCreated; <see cref="ReviewStatus"/> for ReviewStatus;
/// <see cref="Verdict"/> for VerdictChanged; <see cref="ThreadStatus"/> and <see cref="IsLesson"/> for ThreadUpdated;
/// <see cref="Thread"/> and <see cref="LessonStatus"/> for LessonUpdated (007, research R-FEED-1).
/// </summary>
public sealed record StoreChange(
    StoreChangeKind Kind,
    ReviewId Review,
    int? Round,
    ThreadId? Thread,
    long? Comment,
    ReviewStatus? ReviewStatus,
    Verdict? Verdict,
    ThreadStatus? ThreadStatus,
    bool? IsLesson,
    LessonProposalStatus? LessonStatus = null);

/// <summary>
/// Detects store changes for the event stream (contracts/core-api-additions.md §2, research R-SQL-DV-1).
/// Holds its own long-lived connection; <see cref="Poll"/> reads <c>PRAGMA data_version</c> in autocommit
/// mode and, only when it changed, takes "watermarks" in one short read transaction and diffs them
/// against the previous ones. <c>data_version</c> changes only on commits by <em>other</em> connections
/// (other processes or other connections of this process); the feed itself never writes.
/// Not thread-safe: call it from a single polling loop.
/// </summary>
public sealed class StoreChangeFeed : IDisposable
{
    private readonly SqliteConnection connection;
    private long dataVersion;
    private Watermarks marks;

    /// <summary>Opens its own long-lived connection and captures the initial watermarks.</summary>
    public StoreChangeFeed(ArvStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        connection = store.OpenConnection();
        try
        {
            // data_version first, snapshot second: a commit in between lands in the snapshot and the
            // next poll sees a new data_version, re-reads and finds an empty diff (no loss, no repeat).
            dataVersion = ReadDataVersion();
            marks = Capture(sinceCommentId: long.MaxValue);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns an empty list without other queries when <c>PRAGMA data_version</c> is unchanged since the
    /// last call. Otherwise captures watermarks in one read transaction and returns the difference ordered
    /// ReviewStatus, RoundCreated, VerdictChanged, ThreadUpdated, CommentCreated, LessonUpdated (within a kind by id).
    /// </summary>
    public IReadOnlyList<StoreChange> Poll()
    {
        var version = ReadDataVersion();
        if (version == dataVersion)
        {
            return [];
        }

        // dataVersion moves only after a successful capture: a failed one is retried on the next poll.
        var previous = marks;
        var current = Capture(previous.MaxCommentId);
        marks = current;
        dataVersion = version;
        return Diff(previous, current);
    }

    public void Dispose() => connection.Dispose();

    private long ReadDataVersion()
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA data_version";
        return (long)command.ExecuteScalar()!;
    }

    private static List<StoreChange> Diff(Watermarks previous, Watermarks current)
    {
        var changes = new List<StoreChange>();

        foreach (var (id, status) in current.Reviews.OrderBy(p => p.Key))
        {
            if (previous.Reviews.TryGetValue(id, out var old) && old != status)
            {
                changes.Add(new StoreChange(
                    StoreChangeKind.ReviewStatus, new ReviewId(id), null, null, null, status, null, null, null));
            }
        }

        var rounds = current.Rounds.OrderBy(p => p.Key).ToList();
        foreach (var (id, round) in rounds)
        {
            if (id > previous.MaxRoundId)
            {
                changes.Add(new StoreChange(
                    StoreChangeKind.RoundCreated, new ReviewId(round.ReviewId), round.Number, null, null, null, null, null, null));
            }
        }

        foreach (var (id, round) in rounds)
        {
            if (previous.Rounds.TryGetValue(id, out var old) && old.Verdict != round.Verdict)
            {
                changes.Add(new StoreChange(
                    StoreChangeKind.VerdictChanged, new ReviewId(round.ReviewId), round.Number, null, null, null, round.Verdict, null, null));
            }
        }

        foreach (var (id, thread) in current.Threads.OrderBy(p => p.Key))
        {
            if (previous.Threads.TryGetValue(id, out var old)
                && (old.Status != thread.Status || old.IsLesson != thread.IsLesson))
            {
                changes.Add(new StoreChange(
                    StoreChangeKind.ThreadUpdated,
                    new ReviewId(thread.ReviewId),
                    null,
                    new ThreadId(id),
                    null,
                    null,
                    null,
                    thread.Status,
                    thread.IsLesson));
            }
        }

        foreach (var comment in current.NewComments)
        {
            changes.Add(new StoreChange(
                StoreChangeKind.CommentCreated,
                new ReviewId(comment.ReviewId),
                null,
                new ThreadId(comment.ThreadId),
                comment.Id,
                null,
                null,
                null,
                null));
        }

        // A new lesson proposal or a change of its status (one per proposal, by id).
        foreach (var (id, lesson) in current.Lessons.OrderBy(p => p.Key))
        {
            if (!previous.Lessons.TryGetValue(id, out var old) || old.Status != lesson.Status)
            {
                changes.Add(new StoreChange(
                    StoreChangeKind.LessonUpdated,
                    new ReviewId(lesson.ReviewId),
                    null,
                    new ThreadId(lesson.ThreadId),
                    null,
                    null,
                    null,
                    null,
                    null,
                    lesson.Status));
            }
        }

        return changes;
    }

    /// <summary>Reads all watermarks in one deferred read transaction (a consistent WAL snapshot).</summary>
    private Watermarks Capture(long sinceCommentId)
    {
        Execute("BEGIN");
        try
        {
            var reviews = new Dictionary<long, ReviewStatus>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT id, status FROM review";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    reviews[reader.GetInt64(0)] = ReviewEnums.ParseReviewStatus(reader.GetString(1));
                }
            }

            var rounds = new Dictionary<long, RoundMark>();
            long maxRoundId = 0;
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT id, review_id, number, verdict FROM round";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var id = reader.GetInt64(0);
                    rounds[id] = new RoundMark(reader.GetInt64(1), reader.GetInt32(2), ReviewEnums.ParseVerdict(reader.GetString(3)));
                    maxRoundId = Math.Max(maxRoundId, id);
                }
            }

            var threads = new Dictionary<long, ThreadMark>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT id, review_id, status, is_lesson FROM thread";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    threads[reader.GetInt64(0)] = new ThreadMark(
                        reader.GetInt64(1), ReviewEnums.ParseThreadStatus(reader.GetString(2)), reader.GetInt64(3) != 0);
                }
            }

            long maxCommentId;
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT COALESCE(MAX(id), 0) FROM comment";
                maxCommentId = (long)command.ExecuteScalar()!;
            }

            var newComments = new List<CommentMark>();
            if (maxCommentId > sinceCommentId)
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT c.id, c.thread_id, t.review_id FROM comment c JOIN thread t ON t.id = c.thread_id WHERE c.id > $since ORDER BY c.id";
                command.Parameters.AddWithValue("$since", sinceCommentId);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    newComments.Add(new CommentMark(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
                }
            }

            var lessons = new Dictionary<long, LessonMark>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    "SELECT p.id, p.thread_id, t.review_id, p.status FROM lesson_proposal p JOIN thread t ON t.id = p.thread_id";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    lessons[reader.GetInt64(0)] = new LessonMark(
                        reader.GetInt64(1), reader.GetInt64(2), LessonEnums.ParseStatus(reader.GetString(3)));
                }
            }

            Execute("COMMIT");
            return new Watermarks(maxRoundId, maxCommentId, reviews, rounds, threads, newComments, lessons);
        }
        catch
        {
            try
            {
                Execute("ROLLBACK");
            }
            catch (SqliteException)
            {
                // No transaction is active any more.
            }

            throw;
        }
    }

    private void Execute(string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private readonly record struct RoundMark(long ReviewId, int Number, Verdict Verdict);

    private readonly record struct ThreadMark(long ReviewId, ThreadStatus Status, bool IsLesson);

    private readonly record struct CommentMark(long Id, long ThreadId, long ReviewId);

    private readonly record struct LessonMark(long ThreadId, long ReviewId, LessonProposalStatus Status);

    private sealed record Watermarks(
        long MaxRoundId,
        long MaxCommentId,
        Dictionary<long, ReviewStatus> Reviews,
        Dictionary<long, RoundMark> Rounds,
        Dictionary<long, ThreadMark> Threads,
        List<CommentMark> NewComments,
        Dictionary<long, LessonMark> Lessons);
}
