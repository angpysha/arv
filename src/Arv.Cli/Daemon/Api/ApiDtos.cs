using Arv.Core.Diffs;
using Arv.Core.Lessons;
using Arv.Core.Reviews;

namespace Arv.Cli.Daemon.Api;

// Wire shapes of contracts/rest-api.md, events.md and serve-cli.md. Positional records: the
// declaration order is the JSON key order, every key is always written (null when absent), and
// ApiJsonContext (source-generated, snake_case) serializes them without reflection. Domain records
// are never serialized directly: ids become "r_12"/"t3" and enums the schema strings.

internal sealed record ReviewDto(
    string Id,
    string Branch,
    string TargetBranch,
    string Kind,
    string? Feature,
    string Status,
    string CreatedAt);

internal sealed record RoundDto(
    int Number,
    string BaseSha,
    string HeadSha,
    string TreeHash,
    string Summary,
    string Verdict,
    string? VerdictNote,
    string CreatedAt);

internal sealed record CommentDto(long Id, string Thread, int Round, string Author, string Body, string CreatedAt);

internal sealed record ThreadDto(
    string Id,
    string Review,
    int Round,
    string File,
    string Side,
    int LineStart,
    int LineEnd,
    string Type,
    string Status,
    bool IsLesson,
    LessonProposalDto? Lesson,
    IReadOnlyList<CommentDto> Comments);

/// <summary>The current lesson proposal of a thread (specs/007-lessons/contracts/rest-api.md).</summary>
internal sealed record LessonProposalDto(
    string Kind,
    string Status,
    string Author,
    int Round,
    string? Title,
    string? Body,
    string? Repeats,
    string? Lesson,
    string? Note,
    string CreatedAt,
    string? DecidedAt);

/// <summary>One line of a lesson's <c>## Occurrences</c>.</summary>
internal sealed record LessonOccurrenceDto(
    string Date,
    string StoreKey,
    string Review,
    string Thread,
    string Branch,
    string File,
    int LineStart,
    int LineEnd);

/// <summary>An approved lesson read from its file.</summary>
internal sealed record LessonDto(
    string Id,
    string Title,
    int Count,
    string Created,
    string Updated,
    string Body,
    string File,
    IReadOnlyList<LessonOccurrenceDto> Occurrences);

/// <summary>
/// <c>GET /api/lessons</c>. <c>StoreKey</c> is this work tree's key, so a client can tell which occurrences are
/// reviews it can open.
/// </summary>
internal sealed record LessonListDto(IReadOnlyList<LessonDto> Lessons, IReadOnlyList<string> Skipped, string StoreKey);

/// <summary><c>POST /api/threads/{t}/lesson/approve</c>: <c>{}</c>, or the human's edit with both keys.</summary>
internal sealed record ApproveLessonRequest(string? Title = null, string? Body = null);

/// <summary><c>POST /api/threads/{t}/lesson</c>: title and body together, or repeats alone.</summary>
internal sealed record AuthorLessonRequest(string? Title = null, string? Body = null, string? Repeats = null);

/// <summary><c>POST /api/threads/{t}/lesson/reject</c>.</summary>
internal sealed record RejectLessonRequest(string Note);

internal sealed record ReviewStateDto(ReviewDto Review, IReadOnlyList<RoundDto> Rounds, IReadOnlyList<ThreadDto> Threads);

internal sealed record LatestRoundDto(int Number, string Verdict, string Summary, string CreatedAt);

internal sealed record ReviewSummaryDto(ReviewDto Review, LatestRoundDto LatestRound, int OpenThreads);

internal sealed record ReviewListDto(IReadOnlyList<ReviewSummaryDto> Reviews);

internal sealed record DiffLineDto(string Kind, int? OldLine, int? NewLine, string Text, bool NoNewlineAtEnd);

internal sealed record DiffHunkDto(
    int OldStart,
    int OldCount,
    int NewStart,
    int NewCount,
    string Header,
    IReadOnlyList<DiffLineDto> Lines);

internal sealed record FileDiffDto(
    string Path,
    string? OldPath,
    string Status,
    string? OldMode,
    string? NewMode,
    bool IsBinary,
    bool IsTooLarge,
    int Added,
    int Deleted,
    IReadOnlyList<DiffHunkDto> Hunks);

/// <summary>Round diff: <see cref="From"/> is null (the round's base). Interdiff: both are round numbers.</summary>
internal sealed record DiffDto(string Review, int? From, int To, IReadOnlyList<FileDiffDto> Files);

/// <summary>Body of <c>GET /api/reviews/{id}/rounds/{n}/file</c>: the file text in that round's snapshot.</summary>
internal sealed record FileContentDto(string Review, int Round, string Path, string Text);

internal sealed record ErrorBodyDto(string Code, string Message);

internal sealed record ErrorDto(ErrorBodyDto Error);

// ---- requests -------------------------------------------------------------------------------

/// <summary>Body of <c>POST /api/reviews/{id}/threads</c>; every key is required, unknown keys are rejected.</summary>
internal sealed record CreateThreadRequest(int Round, string File, string Side, int LineStart, int LineEnd, string Type, string Body);

/// <summary>Body of <c>POST /api/threads/{id}/comments</c>.</summary>
internal sealed record CreateCommentRequest(string Body);

/// <summary>Body of <c>POST /api/reviews/{id}/rounds/{n}/verdict</c>; <see cref="Note"/> may be omitted.</summary>
internal sealed record VerdictRequest(string Verdict, string? Note = null);

// ---- daemon ---------------------------------------------------------------------------------

/// <summary>Content of <c>.arv/daemon.json</c>.</summary>
internal sealed record DaemonInfoDto(int Pid, int Port, string Url, string Root, string StartedAt, string Version);

/// <summary>The <c>arv serve</c> start record for <c>--format json</c>.</summary>
internal sealed record StartRecordDto(string Url, int Port, int Pid);

// ---- events ---------------------------------------------------------------------------------

internal sealed record RoundCreatedEvent(string Review, int Round);

internal sealed record CommentCreatedEvent(string Review, string Thread, long Comment);

internal sealed record VerdictChangedEvent(string Review, int Round, string Verdict);

internal sealed record ThreadUpdatedEvent(string Review, string Thread, string Status, bool IsLesson);

internal sealed record LessonUpdatedEvent(string Review, string Thread, string Status);

internal sealed record ReviewUpdatedEvent(string Review, string Status);

/// <summary>Domain → wire mapping (data-model "Відображення доменних моделей на JSON").</summary>
internal static class ApiMapper
{
    public static ReviewDto ToDto(Review r) => new(
        r.Id.Format(),
        r.Branch,
        r.TargetBranch,
        r.Kind.ToDbString(),
        r.Feature,
        r.Status.ToDbString(),
        r.CreatedAt);

    public static RoundDto ToDto(Round r) => new(
        r.Number,
        r.BaseSha,
        r.HeadSha,
        r.TreeHash,
        r.Summary,
        r.Verdict.ToDbString(),
        r.VerdictNote,
        r.CreatedAt);

    public static CommentDto ToDto(Comment c) => new(
        c.Id,
        c.ThreadId.Format(),
        c.RoundNumber,
        c.Author.ToDbString(),
        c.Body,
        c.CreatedAt);

    public static ThreadDto ToDto(ThreadView view, LessonProposal? lesson)
    {
        var t = view.Thread;
        var comments = new CommentDto[view.Comments.Count];
        for (var i = 0; i < comments.Length; i++)
        {
            comments[i] = ToDto(view.Comments[i]);
        }

        return new ThreadDto(
            t.Id.Format(),
            t.ReviewId.Format(),
            t.RoundNumber,
            t.File,
            t.Side.ToDbString(),
            t.LineStart,
            t.LineEnd,
            t.Type.ToDbString(),
            t.Status.ToDbString(),
            t.IsLesson,
            lesson is null ? null : ToDto(lesson),
            comments);
    }

    /// <summary>A thread with its current lesson proposal, read from <paramref name="options"/> (007).</summary>
    public static ThreadDto ToThreadDto(ThreadView view, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(options);
        return ToDto(view, options.CreateLessons().Current(view.Thread.ReviewId).GetValueOrDefault(view.Thread.Id));
    }

    public static LessonListDto ToDto(LessonCatalog catalog, string storeKey)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var lessons = catalog.Lessons
            .Select(l => new LessonDto(
                l.Id,
                l.Title,
                l.Count,
                l.Created,
                l.Updated,
                l.Body,
                l.RelativePath,
                l.Occurrences
                    .Select(o => new LessonOccurrenceDto(
                        o.Date, o.StoreKey, o.Review.Format(), o.Thread.Format(), o.Branch, o.File, o.LineStart, o.LineEnd))
                    .ToArray()))
            .ToArray();
        return new LessonListDto(lessons, catalog.Skipped.ToArray(), storeKey);
    }

    /// <summary>For <c>new</c>, the approved title and text once approved, else the proposed ones.</summary>
    public static LessonProposalDto ToDto(LessonProposal p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var approved = p.Status == LessonProposalStatus.Approved && p.Kind == LessonProposalKind.New;
        return new LessonProposalDto(
            p.Kind.ToDbString(),
            p.Status.ToDbString(),
            p.Author.ToDbString(),
            p.RoundNumber,
            approved ? p.ApprovedTitle : p.Title,
            approved ? p.ApprovedBody : p.Body,
            p.Repeats,
            p.Lesson,
            p.Note,
            p.CreatedAt,
            p.DecidedAt);
    }

    public static ReviewStateDto ToDto(ReviewState state, IReadOnlyDictionary<ThreadId, LessonProposal> lessons)
    {
        var rounds = new RoundDto[state.Rounds.Count];
        for (var i = 0; i < rounds.Length; i++)
        {
            rounds[i] = ToDto(state.Rounds[i]);
        }

        var threads = new ThreadDto[state.Threads.Count];
        for (var i = 0; i < threads.Length; i++)
        {
            var view = state.Threads[i];
            threads[i] = ToDto(view, lessons.GetValueOrDefault(view.Thread.Id));
        }

        return new ReviewStateDto(ToDto(state.Review), rounds, threads);
    }

    public static ReviewSummaryDto ToDto(ReviewSummary s) => new(
        ToDto(s.Review),
        new LatestRoundDto(s.LatestRound.Number, s.LatestRound.Verdict.ToDbString(), s.LatestRound.Summary, s.LatestRound.CreatedAt),
        s.OpenThreads);

    public static ReviewListDto ToDto(IReadOnlyList<ReviewSummary> list)
    {
        var items = new ReviewSummaryDto[list.Count];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = ToDto(list[i]);
        }

        return new ReviewListDto(items);
    }

    public static DiffDto ToDto(ReviewId review, int? from, int to, TreeDiff diff)
    {
        var files = new FileDiffDto[diff.Files.Count];
        for (var i = 0; i < files.Length; i++)
        {
            files[i] = ToDto(diff.Files[i]);
        }

        return new DiffDto(review.Format(), from, to, files);
    }

    private static FileDiffDto ToDto(FileDiff f)
    {
        var hunks = new DiffHunkDto[f.Hunks.Count];
        for (var i = 0; i < hunks.Length; i++)
        {
            var h = f.Hunks[i];
            var lines = new DiffLineDto[h.Lines.Count];
            for (var j = 0; j < lines.Length; j++)
            {
                var l = h.Lines[j];
                lines[j] = new DiffLineDto(ToWire(l.Kind), l.OldLine, l.NewLine, l.Text, l.NoNewlineAtEnd);
            }

            hunks[i] = new DiffHunkDto(h.OldStart, h.OldCount, h.NewStart, h.NewCount, h.Header, lines);
        }

        return new FileDiffDto(
            f.Path,
            f.OldPath,
            ToWire(f.Status),
            f.OldMode,
            f.NewMode,
            f.IsBinary,
            f.IsTooLarge,
            f.Added,
            f.Deleted,
            hunks);
    }

    private static string ToWire(FileChangeStatus status) => status switch
    {
        FileChangeStatus.Added => "added",
        FileChangeStatus.Modified => "modified",
        FileChangeStatus.Deleted => "deleted",
        FileChangeStatus.Renamed => "renamed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown file change status."),
    };

    private static string ToWire(DiffLineKind kind) => kind switch
    {
        DiffLineKind.Context => "context",
        DiffLineKind.Added => "added",
        DiffLineKind.Deleted => "deleted",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown diff line kind."),
    };
}
