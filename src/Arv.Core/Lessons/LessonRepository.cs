using System.Globalization;
using Arv.Core.Reviews;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Lessons;

/// <summary>
/// Raw SQL over <c>lesson_proposal</c> (schema v3, specs/007-lessons/data-model.md). Every method runs on
/// the caller's connection and transaction; domain rules and transaction control live in
/// <c>LessonService</c> (and <see cref="ReviewService.SetLesson"/> for withdrawal).
/// </summary>
internal static class LessonRepository
{
    // Proposal columns carry the review id (joined as t) and the round number (joined as r).
    private const string Columns =
        "p.id, p.thread_id, t.review_id, r.number, p.author, p.kind, p.title, p.body, p.repeats, p.status, "
        + "p.note, p.approved_title, p.approved_body, p.lesson, p.created_at, p.decided_at";

    private const string From =
        "FROM lesson_proposal p JOIN thread t ON t.id = p.thread_id JOIN round r ON r.id = p.round_id";

    /// <summary>Inserts a <c>pending</c> proposal; returns its id.</summary>
    public static long Insert(
        SqliteConnection connection,
        ThreadId thread,
        long roundId,
        Author author,
        LessonProposalKind kind,
        string? title,
        string? body,
        string? repeats,
        string createdAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO lesson_proposal (thread_id, round_id, author, kind, title, body, repeats, status, created_at) "
            + "VALUES ($thread, $round, $author, $kind, $title, $body, $repeats, 'pending', $created) RETURNING id";
        command.Parameters.AddWithValue("$thread", thread.Value);
        command.Parameters.AddWithValue("$round", roundId);
        command.Parameters.AddWithValue("$author", author.ToDbString());
        command.Parameters.AddWithValue("$kind", kind.ToDbString());
        command.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
        command.Parameters.AddWithValue("$body", (object?)body ?? DBNull.Value);
        command.Parameters.AddWithValue("$repeats", (object?)repeats ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", createdAt);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>The proposal of <paramref name="thread"/> with <paramref name="status"/> (at most one for pending / approved), or null.</summary>
    public static LessonProposal? FindByStatus(SqliteConnection connection, ThreadId thread, LessonProposalStatus status)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} {From} WHERE p.thread_id = $thread AND p.status = $status ORDER BY p.id DESC LIMIT 1";
        command.Parameters.AddWithValue("$thread", thread.Value);
        command.Parameters.AddWithValue("$status", status.ToDbString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>All proposals of the threads of <paramref name="review"/>, by id.</summary>
    public static List<LessonProposal> ListForReview(SqliteConnection connection, ReviewId review)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} {From} WHERE t.review_id = $review ORDER BY p.id";
        command.Parameters.AddWithValue("$review", review.Value);
        using var reader = command.ExecuteReader();
        var result = new List<LessonProposal>();
        while (reader.Read())
        {
            result.Add(Read(reader));
        }

        return result;
    }

    /// <summary>Moves a <c>pending</c> proposal to a terminal status other than <c>approved</c>.</summary>
    public static void Close(SqliteConnection connection, long id, LessonProposalStatus status, string? note, string decidedAt)
    {
        if (status is LessonProposalStatus.Pending or LessonProposalStatus.Approved)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "use MarkApproved for approval");
        }

        using var command = connection.CreateCommand();
        command.CommandText =
            "UPDATE lesson_proposal SET status = $status, note = $note, decided_at = $decided WHERE id = $id AND status = 'pending'";
        command.Parameters.AddWithValue("$status", status.ToDbString());
        command.Parameters.AddWithValue("$note", (object?)note ?? DBNull.Value);
        command.Parameters.AddWithValue("$decided", decidedAt);
        command.Parameters.AddWithValue("$id", id);
        EnsureOneRow(command, id);
    }

    /// <summary>Moves a <c>pending</c> proposal to <c>approved</c> with the lesson id and, for <c>new</c>, the approved text.</summary>
    public static void MarkApproved(
        SqliteConnection connection, long id, string lesson, string? approvedTitle, string? approvedBody, string decidedAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "UPDATE lesson_proposal SET status = 'approved', lesson = $lesson, approved_title = $title, approved_body = $body, "
            + "decided_at = $decided WHERE id = $id AND status = 'pending'";
        command.Parameters.AddWithValue("$lesson", lesson);
        command.Parameters.AddWithValue("$title", (object?)approvedTitle ?? DBNull.Value);
        command.Parameters.AddWithValue("$body", (object?)approvedBody ?? DBNull.Value);
        command.Parameters.AddWithValue("$decided", decidedAt);
        command.Parameters.AddWithValue("$id", id);
        EnsureOneRow(command, id);
    }

    /// <summary>
    /// Withdraws the <c>pending</c> proposal of <paramref name="thread"/>, if any (FR-014); used by
    /// <see cref="ReviewService.SetLesson"/> inside its transaction. Returns whether a row changed.
    /// </summary>
    public static bool WithdrawPending(SqliteConnection connection, ThreadId thread, string decidedAt)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "UPDATE lesson_proposal SET status = 'withdrawn', decided_at = $decided WHERE thread_id = $thread AND status = 'pending'";
        command.Parameters.AddWithValue("$decided", decidedAt);
        command.Parameters.AddWithValue("$thread", thread.Value);
        return command.ExecuteNonQuery() > 0;
    }

    private static void EnsureOneRow(SqliteCommand command, long id)
    {
        if (command.ExecuteNonQuery() != 1)
        {
            throw new ArvException(
                $"corrupted data: lesson proposal {id.ToString(CultureInfo.InvariantCulture)} is no longer pending");
        }
    }

    private static LessonProposal Read(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        new ThreadId(reader.GetInt64(1)),
        new ReviewId(reader.GetInt64(2)),
        checked((int)reader.GetInt64(3)),
        ReviewEnums.ParseAuthor(reader.GetString(4)),
        LessonEnums.ParseKind(reader.GetString(5)),
        NullableString(reader, 6),
        NullableString(reader, 7),
        NullableString(reader, 8),
        LessonEnums.ParseStatus(reader.GetString(9)),
        NullableString(reader, 10),
        NullableString(reader, 11),
        NullableString(reader, 12),
        NullableString(reader, 13),
        reader.GetString(14),
        NullableString(reader, 15));

    private static string? NullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
