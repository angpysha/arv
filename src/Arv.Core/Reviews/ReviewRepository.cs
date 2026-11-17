using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Reviews;

/// <summary>
/// Raw SQL over the schema v1 tables (docs/plan.md §4.1). Every method runs on the caller's
/// connection (and its transaction, if any); transaction control lives in <see cref="ReviewService"/>.
/// No validation of domain rules here: the service decides, the repository reads and writes.
/// </summary>
internal static class ReviewRepository
{
    private const string ReviewColumns = "id, branch, target_branch, kind, feature, status, created_at";
    private const string RoundColumns = "review_id, number, base_sha, head_sha, tree_hash, summary, verdict, verdict_note, created_at";

    // ---- transactions ----------------------------------------------------------------------

    /// <summary>
    /// <c>BEGIN IMMEDIATE</c>: takes the database write lock up front (waiting up to the connection's
    /// <c>busy_timeout</c>), so the reads that follow cannot be invalidated by another writer.
    /// </summary>
    public static void BeginImmediate(SqliteConnection connection) => Execute(connection, "BEGIN IMMEDIATE");

    public static void Commit(SqliteConnection connection) => Execute(connection, "COMMIT");

    /// <summary>Rolls back if a transaction is still open; some errors roll it back by themselves.</summary>
    public static void RollbackQuietly(SqliteConnection connection)
    {
        try
        {
            Execute(connection, "ROLLBACK");
        }
        catch (SqliteException)
        {
            // No transaction is active any more.
        }
    }

    // ---- review ----------------------------------------------------------------------------

    public static Review? FindReview(SqliteConnection connection, ReviewId id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ReviewColumns} FROM review WHERE id = $id";
        command.Parameters.AddWithValue("$id", id.Value);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadReview(reader) : null;
    }

    /// <summary>The newest review of <paramref name="branch"/> whose status is <c>open</c> or <c>approved</c>, or null.</summary>
    public static Review? FindActiveReview(SqliteConnection connection, string branch)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {ReviewColumns} FROM review WHERE branch = $branch AND status IN ('open', 'approved') ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("$branch", branch);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadReview(reader) : null;
    }

    /// <summary>The review of <paramref name="branch"/> with the highest id, whatever its status, or null.</summary>
    public static Review? FindLatestReview(SqliteConnection connection, string branch)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ReviewColumns} FROM review WHERE branch = $branch ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("$branch", branch);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadReview(reader) : null;
    }

    /// <summary>Inserts a <c>code</c> review with status <c>open</c>; returns its id.</summary>
    public static ReviewId InsertReview(SqliteConnection connection, string branch, string targetBranch, string createdAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO review (branch, target_branch, kind, status, created_at) VALUES ($branch, $target, $kind, $status, $created) RETURNING id";
        command.Parameters.AddWithValue("$branch", branch);
        command.Parameters.AddWithValue("$target", targetBranch);
        command.Parameters.AddWithValue("$kind", ReviewKind.Code.ToDbString());
        command.Parameters.AddWithValue("$status", ReviewStatus.Open.ToDbString());
        command.Parameters.AddWithValue("$created", createdAt);
        return new ReviewId(Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    public static void UpdateReviewStatus(SqliteConnection connection, ReviewId id, ReviewStatus status)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE review SET status = $status WHERE id = $id";
        command.Parameters.AddWithValue("$status", status.ToDbString());
        command.Parameters.AddWithValue("$id", id.Value);
        if (command.ExecuteNonQuery() != 1)
        {
            throw new ArvException($"corrupted data: review {id.Format()} disappeared during an update");
        }
    }

    // ---- round -----------------------------------------------------------------------------

    /// <summary>The round with the highest number of <paramref name="review"/>, or null when it has none.</summary>
    public static Round? FindLatestRound(SqliteConnection connection, ReviewId review)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RoundColumns} FROM round WHERE review_id = $review ORDER BY number DESC LIMIT 1";
        command.Parameters.AddWithValue("$review", review.Value);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRound(reader) : null;
    }

    /// <summary>Round <paramref name="number"/> of <paramref name="review"/>, or null.</summary>
    public static Round? FindRound(SqliteConnection connection, ReviewId review, int number)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RoundColumns} FROM round WHERE review_id = $review AND number = $number";
        command.Parameters.AddWithValue("$review", review.Value);
        command.Parameters.AddWithValue("$number", number);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRound(reader) : null;
    }

    /// <summary>All rounds of <paramref name="review"/> by ascending number.</summary>
    public static List<Round> ListRounds(SqliteConnection connection, ReviewId review)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RoundColumns} FROM round WHERE review_id = $review ORDER BY number";
        command.Parameters.AddWithValue("$review", review.Value);
        using var reader = command.ExecuteReader();
        var rounds = new List<Round>();
        while (reader.Read())
        {
            rounds.Add(ReadRound(reader));
        }

        return rounds;
    }

    /// <summary>Inserts a round with verdict <c>pending</c> (FR-014).</summary>
    public static void InsertRound(
        SqliteConnection connection,
        ReviewId review,
        int number,
        string baseSha,
        string headSha,
        string treeHash,
        string summary,
        string createdAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO round (review_id, number, base_sha, head_sha, tree_hash, summary, verdict, created_at) "
            + "VALUES ($review, $number, $base, $head, $tree, $summary, $verdict, $created)";
        command.Parameters.AddWithValue("$review", review.Value);
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$base", baseSha);
        command.Parameters.AddWithValue("$head", headSha);
        command.Parameters.AddWithValue("$tree", treeHash);
        command.Parameters.AddWithValue("$summary", summary);
        command.Parameters.AddWithValue("$verdict", Verdict.Pending.ToDbString());
        command.Parameters.AddWithValue("$created", createdAt);
        command.ExecuteNonQuery();
    }

    /// <summary>Row id of round <paramref name="number"/> of <paramref name="review"/>, or null.</summary>
    public static long? FindRoundId(SqliteConnection connection, ReviewId review, int number)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM round WHERE review_id = $review AND number = $number";
        command.Parameters.AddWithValue("$review", review.Value);
        command.Parameters.AddWithValue("$number", number);
        var value = command.ExecuteScalar();
        return value is null ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    /// <summary>Row id and number of the latest round of <paramref name="review"/>, or null when it has none.</summary>
    public static (long Id, int Number)? FindLatestRoundKey(SqliteConnection connection, ReviewId review)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, number FROM round WHERE review_id = $review ORDER BY number DESC LIMIT 1";
        command.Parameters.AddWithValue("$review", review.Value);
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetInt64(0), checked((int)reader.GetInt64(1))) : null;
    }

    /// <summary>Sets the verdict and note of round <paramref name="number"/>.</summary>
    public static void UpdateRoundVerdict(SqliteConnection connection, ReviewId review, int number, Verdict verdict, string? note)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE round SET verdict = $verdict, verdict_note = $note WHERE review_id = $review AND number = $number";
        command.Parameters.AddWithValue("$verdict", verdict.ToDbString());
        command.Parameters.AddWithValue("$note", (object?)note ?? DBNull.Value);
        command.Parameters.AddWithValue("$review", review.Value);
        command.Parameters.AddWithValue("$number", number);
        if (command.ExecuteNonQuery() != 1)
        {
            throw new ArvException($"corrupted data: round {number.ToString(CultureInfo.InvariantCulture)} of review {review.Format()} disappeared during an update");
        }
    }

    // ---- thread and comment ----------------------------------------------------------------

    /// <summary>The review a thread belongs to and that review's status, or null when the thread does not exist.</summary>
    public static (ReviewId Review, ReviewStatus Status)? FindThreadOwner(SqliteConnection connection, ThreadId thread)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT r.id, r.status FROM thread t JOIN review r ON r.id = t.review_id WHERE t.id = $thread";
        command.Parameters.AddWithValue("$thread", thread.Value);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? (new ReviewId(reader.GetInt64(0)), ReviewEnums.ParseReviewStatus(reader.GetString(1)))
            : null;
    }

    /// <summary>Inserts a thread with status <c>open</c> and no lesson mark; returns its id.</summary>
    public static ThreadId InsertThread(
        SqliteConnection connection,
        ReviewId review,
        long roundId,
        string file,
        Side side,
        int lineStart,
        int lineEnd,
        ThreadType type)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type, status, is_lesson) "
            + "VALUES ($review, $round, $file, $side, $start, $end, $type, $status, 0) RETURNING id";
        command.Parameters.AddWithValue("$review", review.Value);
        command.Parameters.AddWithValue("$round", roundId);
        command.Parameters.AddWithValue("$file", file);
        command.Parameters.AddWithValue("$side", side.ToDbString());
        command.Parameters.AddWithValue("$start", lineStart);
        command.Parameters.AddWithValue("$end", lineEnd);
        command.Parameters.AddWithValue("$type", type.ToDbString());
        command.Parameters.AddWithValue("$status", ThreadStatus.Open.ToDbString());
        return new ThreadId(Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    /// <summary>Inserts a comment; returns its id.</summary>
    public static long InsertComment(
        SqliteConnection connection,
        ThreadId thread,
        long roundId,
        Author author,
        string body,
        string createdAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO comment (thread_id, round_id, author, body, created_at) VALUES ($thread, $round, $author, $body, $created) RETURNING id";
        command.Parameters.AddWithValue("$thread", thread.Value);
        command.Parameters.AddWithValue("$round", roundId);
        command.Parameters.AddWithValue("$author", author.ToDbString());
        command.Parameters.AddWithValue("$body", body);
        command.Parameters.AddWithValue("$created", createdAt);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public static void UpdateThreadStatus(SqliteConnection connection, ThreadId thread, ThreadStatus status)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE thread SET status = $status WHERE id = $id";
        command.Parameters.AddWithValue("$status", status.ToDbString());
        command.Parameters.AddWithValue("$id", thread.Value);
        EnsureOneThreadRow(command, thread);
    }

    /// <summary>The thread's status, or null when the thread does not exist.</summary>
    public static ThreadStatus? FindThreadStatus(SqliteConnection connection, ThreadId thread)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT status FROM thread WHERE id = $id";
        command.Parameters.AddWithValue("$id", thread.Value);
        return command.ExecuteScalar() is string status ? ReviewEnums.ParseThreadStatus(status) : null;
    }

    public static void UpdateThreadLesson(SqliteConnection connection, ThreadId thread, bool isLesson)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE thread SET is_lesson = $lesson WHERE id = $id";
        command.Parameters.AddWithValue("$lesson", isLesson ? 1 : 0);
        command.Parameters.AddWithValue("$id", thread.Value);
        EnsureOneThreadRow(command, thread);
    }

    private static void EnsureOneThreadRow(SqliteCommand command, ThreadId thread)
    {
        if (command.ExecuteNonQuery() != 1)
        {
            throw new ArvException($"corrupted data: thread {thread.Format()} disappeared during an update");
        }
    }

    /// <summary>
    /// All threads of <paramref name="review"/> by id, each with its comments by id. Two queries for
    /// the whole review (no query per thread), so <c>show</c> stays fast with many threads (SC-007).
    /// </summary>
    public static List<ThreadView> ListThreadViews(SqliteConnection connection, ReviewId review)
    {
        var comments = new Dictionary<long, List<Comment>>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT c.id, c.thread_id, r.number, c.author, c.body, c.created_at "
                + "FROM comment c JOIN thread t ON t.id = c.thread_id JOIN round r ON r.id = c.round_id "
                + "WHERE t.review_id = $review ORDER BY c.thread_id, c.id";
            command.Parameters.AddWithValue("$review", review.Value);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var comment = new Comment(
                    reader.GetInt64(0),
                    new ThreadId(reader.GetInt64(1)),
                    checked((int)reader.GetInt64(2)),
                    ReviewEnums.ParseAuthor(reader.GetString(3)),
                    reader.GetString(4),
                    reader.GetString(5));
                if (!comments.TryGetValue(comment.ThreadId.Value, out var list))
                {
                    list = [];
                    comments.Add(comment.ThreadId.Value, list);
                }

                list.Add(comment);
            }
        }

        using var threads = connection.CreateCommand();
        threads.CommandText =
            "SELECT t.id, t.review_id, r.number, t.file, t.side, t.line_start, t.line_end, t.type, t.status, t.is_lesson "
            + "FROM thread t JOIN round r ON r.id = t.round_id "
            + "WHERE t.review_id = $review ORDER BY t.id";
        threads.Parameters.AddWithValue("$review", review.Value);
        using var rows = threads.ExecuteReader();
        var result = new List<ThreadView>();
        while (rows.Read())
        {
            var thread = new ReviewThread(
                new ThreadId(rows.GetInt64(0)),
                new ReviewId(rows.GetInt64(1)),
                checked((int)rows.GetInt64(2)),
                rows.GetString(3),
                ReviewEnums.ParseSide(rows.GetString(4)),
                checked((int)rows.GetInt64(5)),
                checked((int)rows.GetInt64(6)),
                ReviewEnums.ParseThreadType(rows.GetString(7)),
                ReviewEnums.ParseThreadStatus(rows.GetString(8)),
                rows.GetInt64(9) != 0);
            result.Add(new ThreadView(
                thread,
                comments.TryGetValue(thread.Id.Value, out var list) ? list : []));
        }

        return result;
    }

    // ---- mapping ---------------------------------------------------------------------------

    private static Review ReadReview(SqliteDataReader reader) => new(
        new ReviewId(reader.GetInt64(0)),
        reader.GetString(1),
        reader.GetString(2),
        ReviewEnums.ParseReviewKind(reader.GetString(3)),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        ReviewEnums.ParseReviewStatus(reader.GetString(5)),
        reader.GetString(6));

    private static Round ReadRound(SqliteDataReader reader) => new(
        new ReviewId(reader.GetInt64(0)),
        checked((int)reader.GetInt64(1)),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        ReviewEnums.ParseVerdict(reader.GetString(6)),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        reader.GetString(8));

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
