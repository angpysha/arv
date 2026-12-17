using Arv.Core.Reviews;

namespace Arv.Core.Lessons;

// Domain records of 007 (specs/007-lessons/data-model.md "Доменні типи"). Positional records only,
// so the daemon can map them to source-generated DTOs. Timestamps are UtcTimestamp strings.

/// <summary>
/// A row of <c>lesson_proposal</c>. <see cref="Title"/>/<see cref="Body"/> are the proposed text of a
/// <see cref="LessonProposalKind.New"/> proposal, <see cref="Repeats"/> the lesson id of a repeat;
/// <see cref="ApprovedTitle"/>/<see cref="ApprovedBody"/> what went into the file; <see cref="Lesson"/>
/// the lesson id once approved.
/// </summary>
public sealed record LessonProposal(
    long Id,
    ThreadId Thread,
    ReviewId Review,
    int RoundNumber,
    Author Author,
    LessonProposalKind Kind,
    string? Title,
    string? Body,
    string? Repeats,
    LessonProposalStatus Status,
    string? Note,
    string? ApprovedTitle,
    string? ApprovedBody,
    string? Lesson,
    string CreatedAt,
    string? DecidedAt);

/// <summary>A marked thread that waits for a proposal (<c>show</c>/<c>wait</c> field <c>lessons</c>), with the note of its last rejected proposal.</summary>
public sealed record LessonRequest(ThreadView Thread, string? Note);

/// <summary>Where a lesson was flagged: one line of the file's <c>## Occurrences</c> list (contracts/lesson-file.md).</summary>
public sealed record LessonOccurrence(
    string Date,
    string StoreKey,
    ReviewId Review,
    ThreadId Thread,
    string Branch,
    string File,
    int LineStart,
    int LineEnd);

/// <summary>An approved lesson read from <c>.arv/lessons/&lt;id&gt;.md</c>; <see cref="RelativePath"/> uses <c>/</c>.</summary>
public sealed record Lesson(
    string Id,
    string Title,
    int Count,
    string Created,
    string Updated,
    string Body,
    IReadOnlyList<LessonOccurrence> Occurrences,
    string RelativePath);

/// <summary>All lessons of a work tree (count descending, then id ordinally) and the files that could not be read.</summary>
public sealed record LessonCatalog(IReadOnlyList<Lesson> Lessons, IReadOnlyList<string> Skipped);
