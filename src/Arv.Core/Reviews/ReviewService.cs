using System.Globalization;
using System.Text;
using Arv.Core.Diffs;
using Arv.Core.Repo;
using Arv.Core.Snapshots;
using Arv.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Reviews;

/// <summary>
/// Review operations over one work tree and its store (contracts/core-api.md §6). Every operation
/// opens its own connection; writes run in one explicit <c>BEGIN IMMEDIATE</c> transaction, so
/// instances in different processes are safe together. An instance is not shared between threads.
/// </summary>
public sealed class ReviewService
{
    /// <summary>Target branch when neither <c>--target</c> nor an existing review gives one (FR-006).</summary>
    public const string DefaultTarget = "main";

    // The outside-the-lock phase is redone when another process changed the branch's review (and
    // with it the implied target) in between; more than a couple of rounds means something is off.
    private const int MaxSubmitAttempts = 3;

    private readonly RepoInfo repo;
    private readonly ArvStore store;
    private readonly Git git;
    private readonly TimeProvider time;

    public ReviewService(RepoInfo repo, ArvStore store, Git git, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(git);
        this.repo = repo;
        this.store = store;
        this.git = git;
        this.time = time ?? TimeProvider.System;
    }

    // ---- submit (FR-006…FR-015, research R-CONC-1) -----------------------------------------

    /// <summary>
    /// Snapshots the work tree and records it as a new round of the current branch's review, creating
    /// the review when the branch has none that is <c>open</c> or <c>approved</c>. When the snapshot
    /// tree and the base equal the latest round, nothing is written and the result is
    /// <see cref="SubmitResult.Unchanged"/>.
    /// </summary>
    /// <param name="summary">Round summary; must not be empty after trimming.</param>
    /// <param name="target">Explicit target branch (<c>--target</c>), or null for the review's target / <c>main</c>.</param>
    /// <exception cref="ReviewException">Empty summary (Invalid) or a target that differs from the review's (Conflict).</exception>
    /// <exception cref="ArvException">Repository state, target, merge base, snapshot or ref failures.</exception>
    public SubmitResult Submit(string summary, string? target) => SubmitCore(summary, target, tree: null);

    /// <summary>Test seam: <see cref="Submit"/> with a ready tree instead of a work tree snapshot.</summary>
    internal SubmitResult SubmitTree(string summary, string? target, string tree)
    {
        ArgumentException.ThrowIfNullOrEmpty(tree);
        return SubmitCore(summary, target, tree);
    }

    // ---- read (FR-035) ---------------------------------------------------------------------

    /// <summary>
    /// The review <c>show</c> picks for <paramref name="branch"/>: the <c>open</c> or <c>approved</c>
    /// one, otherwise the one with the highest id (closed), otherwise null.
    /// </summary>
    public ReviewState? FindForBranch(string branch)
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        using var connection = store.OpenConnection();
        var review = ReviewRepository.FindActiveReview(connection, branch)
            ?? ReviewRepository.FindLatestReview(connection, branch);
        return review is null ? null : LoadState(connection, review);
    }

    /// <summary>Full state of review <paramref name="id"/>; <see cref="ReviewException"/> (NotFound) when it does not exist.</summary>
    public ReviewState Get(ReviewId id)
    {
        using var connection = store.OpenConnection();
        var review = ReviewRepository.FindReview(connection, id) ?? throw NotFound(id);
        return LoadState(connection, review);
    }

    /// <summary>
    /// Every review of the store by descending id, each with its latest round and its count of
    /// <c>open</c> threads (contracts/core-api-additions.md §1). One read transaction, one query, no git.
    /// An empty store gives an empty list.
    /// </summary>
    public IReadOnlyList<ReviewSummary> List()
    {
        using var connection = store.OpenConnection();
        return InReadTransaction(connection, () => ReviewRepository.ListReviewSummaries(connection));
    }

    /// <summary>
    /// Thread <paramref name="id"/> with its comments by id, as in <see cref="ReviewState.Threads"/>.
    /// One read transaction, no git.
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such thread.</exception>
    public ThreadView GetThread(ThreadId id)
    {
        using var connection = store.OpenConnection();
        return InReadTransaction(connection, () => ReviewRepository.FindThreadView(connection, id))
            ?? throw new ReviewException(ReviewErrorKind.NotFound, $"thread {id.Format()} not found.");
    }

    // ---- diff (FR-019…FR-023) --------------------------------------------------------------

    /// <summary>
    /// Diff of round <paramref name="round"/>: from the tree of its <c>base_sha</c> to its snapshot tree.
    /// Computed from stored git objects only; nothing is written.
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such review or round, or its snapshot objects are gone.</exception>
    public TreeDiff GetRoundDiff(ReviewId id, int round)
    {
        var r = LoadRounds(id, round)[0];
        var from = r.BaseSha + "^{tree}";
        EnsureObjectsAvailable(id, r.Number, from, r.TreeHash);
        return DiffEngine.Compute(repo, git, from, r.TreeHash);
    }

    /// <summary>
    /// Interdiff: from the snapshot tree of <paramref name="fromRound"/> to that of <paramref name="toRound"/>
    /// (FR-020). Files equal in both snapshots are not listed. The rounds may come in either order; for
    /// equal numbers the result is empty without running git. A base change between the rounds shows up
    /// as changes too (documented simplification, spec Assumptions).
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such review or round, or snapshot objects are gone.</exception>
    public TreeDiff GetInterdiff(ReviewId id, int fromRound, int toRound)
    {
        var rounds = LoadRounds(id, fromRound, toRound);
        if (fromRound == toRound)
        {
            return new TreeDiff { Files = [] };
        }

        EnsureObjectsAvailable(id, rounds[0].Number, rounds[0].TreeHash);
        EnsureObjectsAvailable(id, rounds[1].Number, rounds[1].TreeHash);
        return DiffEngine.Compute(repo, git, rounds[0].TreeHash, rounds[1].TreeHash);
    }

    /// <summary>
    /// Text of one file in the snapshot of round <paramref name="round"/> (markdown preview in the UI).
    /// <paramref name="path"/> is repository-relative with <c>/</c>, as in the diff model.
    /// </summary>
    /// <exception cref="ReviewException">
    /// NotFound: no such review, round or file in the snapshot, or the snapshot is gone. Invalid: a bad
    /// path, a binary file, or a file over <see cref="DiffLimits.MaxPatchBytes"/>.
    /// </exception>
    public string GetRoundFile(ReviewId id, int round, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!IsSnapshotPath(path))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, $"invalid file path '{path}'");
        }

        var r = LoadRounds(id, round)[0];
        EnsureObjectsAvailable(id, r.Number, r.TreeHash);
        var spec = r.TreeHash + ":" + path;

        var type = git.Run(repo.Root, "cat-file", "-t", spec);
        if (!type.Success || type.Stdout.Trim() != "blob")
        {
            throw new ReviewException(
                ReviewErrorKind.NotFound,
                $"no file '{path}' in {id.Format()} round {round.ToString(CultureInfo.InvariantCulture)}");
        }

        var size = git.Run(repo.Root, "cat-file", "-s", spec);
        if (!size.Success || !long.TryParse(size.Stdout.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes))
        {
            throw TempIndex.Failure("cannot read the snapshot file", size.Stderr);
        }

        if (bytes > DiffLimits.MaxPatchBytes)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, $"file '{path}' is too large to show");
        }

        var blob = git.RunRaw(repo.Root, null, "cat-file", "blob", spec);
        if (!blob.Success)
        {
            throw TempIndex.Failure("cannot read the snapshot file", blob.Stderr);
        }

        if (Array.IndexOf(blob.Stdout, (byte)0) >= 0)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, $"file '{path}' is binary");
        }

        // Raw bytes, so CRLF is kept; a UTF-8 BOM is dropped.
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false)
            .GetString(blob.Stdout)
            .TrimStart('﻿');
    }

    /// <summary>A relative path of the snapshot tree: '/'-separated, no empty, '.' or '..' segments, not in .arv/.</summary>
    private static bool IsSnapshotPath(string path)
    {
        if (path.Length == 0 || path.Contains('\\', StringComparison.Ordinal) || path.Contains(':', StringComparison.Ordinal)
            || path.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        var segments = path.Split('/');
        if (string.Equals(segments[0], ".arv", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    // ---- threads and comments (FR-026…FR-029) ----------------------------------------------

    /// <summary>
    /// Creates a thread anchored to lines of one side of a file in the diff of
    /// <see cref="NewThread.Round"/>, together with its first comment, in one transaction (FR-026).
    /// The round may be any round of a review that is not closed; the first comment, like every
    /// comment, is bound to the review's latest round at write time (FR-028).
    /// </summary>
    /// <exception cref="ReviewException">
    /// NotFound: no such review or round, or its snapshot objects are gone. Conflict: the review is closed.
    /// Invalid: empty body, bad type / side / author, bad line range, a file not in the round diff,
    /// a binary file, a side the file does not have, or lines beyond the file's end on that side.
    /// </exception>
    public ThreadView CreateThread(NewThread request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Cheap checks first, on a short connection; repeated under the lock below.
        Round round;
        using (var connection = store.OpenConnection())
        {
            var review = ReviewRepository.FindReview(connection, request.Review) ?? throw NotFound(request.Review);
            EnsureNotClosed(review.Id, review.Status);
            round = (request.Round < 1 ? null : ReviewRepository.FindRound(connection, review.Id, request.Round))
                ?? throw RoundNotFound(review.Id, request.Round);
        }

        ValidateThreadInput(request);

        // Git work outside the write lock: the anchor is checked against this round's own diff.
        var from = round.BaseSha + "^{tree}";
        EnsureObjectsAvailable(request.Review, round.Number, from, round.TreeHash);
        var diff = DiffEngine.Compute(repo, git, from, round.TreeHash);
        ValidateAnchor(request, round, diff);

        using var write = store.OpenConnection();
        ReviewRepository.BeginImmediate(write);
        try
        {
            var review = ReviewRepository.FindReview(write, request.Review) ?? throw NotFound(request.Review);
            EnsureNotClosed(review.Id, review.Status);
            var roundId = ReviewRepository.FindRoundId(write, review.Id, round.Number)
                ?? throw RoundNotFound(review.Id, round.Number);
            var latest = LatestRoundKey(write, review.Id);

            var now = UtcTimestamp.Format(time.GetUtcNow());
            var threadId = ReviewRepository.InsertThread(
                write, review.Id, roundId, request.File, request.Side, request.LineStart, request.LineEnd, request.Type);
            var commentId = ReviewRepository.InsertComment(write, threadId, latest.Id, request.Author, request.Body, now);
            ReviewRepository.Commit(write);

            var thread = new ReviewThread(
                threadId,
                review.Id,
                round.Number,
                request.File,
                request.Side,
                request.LineStart,
                request.LineEnd,
                request.Type,
                ThreadStatus.Open,
                IsLesson: false);
            return new ThreadView(thread, [new Comment(commentId, threadId, latest.Number, request.Author, request.Body, now)]);
        }
        catch
        {
            ReviewRepository.RollbackQuietly(write);
            throw;
        }
    }

    /// <summary>Adds a comment to <paramref name="thread"/>, bound to the review's latest round at write time (FR-028).</summary>
    /// <exception cref="ReviewException">NotFound: no such thread. Conflict: its review is closed. Invalid: empty body or bad author.</exception>
    public Comment AddComment(ThreadId thread, Author author, string body) =>
        InThreadTransaction(thread, (connection, review) =>
        {
            // Input checks after the thread checks: NotFound, then Conflict, then Invalid, as in CreateThread.
            if (string.IsNullOrWhiteSpace(body))
            {
                throw new ReviewException(ReviewErrorKind.Invalid, "comment body must not be empty.");
            }

            if (!IsDefined(author))
            {
                throw new ReviewException(ReviewErrorKind.Invalid, "author must be 'human' or 'agent'.");
            }

            var latest = LatestRoundKey(connection, review);
            var now = UtcTimestamp.Format(time.GetUtcNow());
            var id = ReviewRepository.InsertComment(connection, thread, latest.Id, author, body, now);
            return new Comment(id, thread, latest.Number, author, body, now);
        });

    /// <summary>
    /// Adds a comment to <paramref name="thread"/> like <see cref="AddComment"/> and, when
    /// <paramref name="resolve"/> is set, marks the thread <c>resolved</c> in the same transaction
    /// (research R-REPLY-1). Without <paramref name="resolve"/> the status is left as it is.
    /// </summary>
    /// <returns>The review, the thread status after the operation and the new comment.</returns>
    /// <exception cref="ReviewException">NotFound: no such thread. Conflict: its review is closed. Invalid: empty body or bad author.</exception>
    public ReplyResult Reply(ThreadId thread, Author author, string body, bool resolve) =>
        InThreadTransaction(thread, (connection, review) =>
        {
            // Same order and messages as AddComment: NotFound, then Conflict, then Invalid.
            if (string.IsNullOrWhiteSpace(body))
            {
                throw new ReviewException(ReviewErrorKind.Invalid, "comment body must not be empty.");
            }

            if (!IsDefined(author))
            {
                throw new ReviewException(ReviewErrorKind.Invalid, "author must be 'human' or 'agent'.");
            }

            var latest = LatestRoundKey(connection, review);
            var now = UtcTimestamp.Format(time.GetUtcNow());
            var id = ReviewRepository.InsertComment(connection, thread, latest.Id, author, body, now);
            if (resolve)
            {
                ReviewRepository.UpdateThreadStatus(connection, thread, ThreadStatus.Resolved);
            }

            var status = ReviewRepository.FindThreadStatus(connection, thread)
                ?? throw new ArvException($"corrupted data: thread {thread.Format()} disappeared during a reply");
            return new ReplyResult(review, status, new Comment(id, thread, latest.Number, author, body, now));
        });

    /// <summary>Sets the thread status; both directions are allowed, an unchanged value is a no-op write (FR-029).</summary>
    /// <exception cref="ReviewException">NotFound: no such thread. Conflict: its review is closed. Invalid: bad status.</exception>
    public void SetThreadStatus(ThreadId thread, ThreadStatus status) =>
        InThreadTransaction(thread, (connection, _) =>
        {
            if (status is not (ThreadStatus.Open or ThreadStatus.Resolved))
            {
                throw new ReviewException(ReviewErrorKind.Invalid, "thread status must be 'open' or 'resolved'.");
            }

            ReviewRepository.UpdateThreadStatus(connection, thread, status);
            return true;
        });

    /// <summary>
    /// Turns the lesson mark of a thread on or off (FR-029). Turning it off withdraws the thread's
    /// <c>pending</c> lesson proposal in the same transaction (007 FR-014); approved lessons stay.
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such thread. Conflict: its review is closed.</exception>
    public void SetLesson(ThreadId thread, bool isLesson) =>
        InThreadTransaction(thread, (connection, _) =>
        {
            ReviewRepository.UpdateThreadLesson(connection, thread, isLesson);
            if (!isLesson)
            {
                Lessons.LessonRepository.WithdrawPending(connection, thread, UtcTimestamp.Format(time.GetUtcNow()));
            }

            return true;
        });

    // ---- verdict and close (FR-017, FR-018, FR-030) ----------------------------------------

    /// <summary>
    /// Sets the verdict of the latest round, replacing an earlier one (FR-030). <c>approved</c> moves the
    /// review to <c>approved</c>; <c>changes_requested</c> on an <c>approved</c> review moves it back to
    /// <c>open</c> (FR-017, OQ-6). An empty or whitespace note is stored as null.
    /// </summary>
    /// <exception cref="ReviewException">
    /// NotFound: no such review or round. Conflict: the review is closed.
    /// Invalid: not the latest round, or a verdict other than approved / changes_requested.
    /// </exception>
    public void SetVerdict(ReviewId id, int round, Verdict verdict, string? note)
    {
        using var connection = store.OpenConnection();
        ReviewRepository.BeginImmediate(connection);
        try
        {
            var review = ReviewRepository.FindReview(connection, id) ?? throw NotFound(id);
            EnsureNotClosed(id, review.Status);
            var latest = LatestRoundKey(connection, id);
            if (round < 1 || round > latest.Number)
            {
                throw RoundNotFound(id, round);
            }

            if (round != latest.Number)
            {
                throw new ReviewException(
                    ReviewErrorKind.Invalid,
                    $"a verdict can only be given for the latest round ({latest.Number.ToString(CultureInfo.InvariantCulture)}) of review {id.Format()}.");
            }

            if (verdict is not (Verdict.Approved or Verdict.ChangesRequested))
            {
                throw new ReviewException(ReviewErrorKind.Invalid, "verdict must be 'approved' or 'changes_requested'.");
            }

            ReviewRepository.UpdateRoundVerdict(
                connection, id, round, verdict, string.IsNullOrWhiteSpace(note) ? null : note.Trim());

            if (verdict == Verdict.Approved && review.Status == ReviewStatus.Open)
            {
                ReviewRepository.UpdateReviewStatus(connection, id, ReviewStatus.Approved);
            }
            else if (verdict == Verdict.ChangesRequested && review.Status == ReviewStatus.Approved)
            {
                ReviewRepository.UpdateReviewStatus(connection, id, ReviewStatus.Open);
            }

            ReviewRepository.Commit(connection);
        }
        catch
        {
            ReviewRepository.RollbackQuietly(connection);
            throw;
        }
    }

    /// <summary>
    /// Closes the review (<c>open</c>/<c>approved</c> → <c>closed</c>, FR-017) and then deletes all of
    /// its refs under <c>refs/arv/</c> (FR-018). Rows stay in the database. The refs are deleted after
    /// COMMIT: if that fails, the review stays closed and the <see cref="ArvException"/> propagates;
    /// a repeated close is a Conflict, so leftover refs then have to be removed by hand.
    /// </summary>
    /// <exception cref="ReviewException">NotFound: no such review. Conflict: already closed.</exception>
    /// <exception cref="ArvException">The refs could not be deleted (the review is closed nonetheless).</exception>
    public void Close(ReviewId id)
    {
        using (var connection = store.OpenConnection())
        {
            ReviewRepository.BeginImmediate(connection);
            try
            {
                var review = ReviewRepository.FindReview(connection, id) ?? throw NotFound(id);
                EnsureNotClosed(id, review.Status);
                ReviewRepository.UpdateReviewStatus(connection, id, ReviewStatus.Closed);
                ReviewRepository.Commit(connection);
            }
            catch
            {
                ReviewRepository.RollbackQuietly(connection);
                throw;
            }
        }

        ArvRefs.DeleteReview(repo, git, ArvRefs.ReviewPrefix(store.StoreKey, id));
    }

    // ---- thread internals ------------------------------------------------------------------

    /// <summary>Runs <paramref name="action"/> under <c>BEGIN IMMEDIATE</c> after checking that the thread exists and its review is not closed.</summary>
    private T InThreadTransaction<T>(ThreadId thread, Func<SqliteConnection, ReviewId, T> action)
    {
        using var connection = store.OpenConnection();
        ReviewRepository.BeginImmediate(connection);
        try
        {
            var owner = ReviewRepository.FindThreadOwner(connection, thread)
                ?? throw new ReviewException(ReviewErrorKind.NotFound, $"thread {thread.Format()} not found.");
            EnsureNotClosed(owner.Review, owner.Status);
            var result = action(connection, owner.Review);
            ReviewRepository.Commit(connection);
            return result;
        }
        catch
        {
            ReviewRepository.RollbackQuietly(connection);
            throw;
        }
    }

    private static (long Id, int Number) LatestRoundKey(SqliteConnection connection, ReviewId review) =>
        ReviewRepository.FindLatestRoundKey(connection, review)
            ?? throw new ArvException($"corrupted data: review {review.Format()} has no rounds");

    /// <summary>Request checks that need neither the database nor git.</summary>
    private static void ValidateThreadInput(NewThread request)
    {
        if (string.IsNullOrWhiteSpace(request.Body))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "thread body (the first comment) must not be empty.");
        }

        if (!IsDefined(request.Type))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "thread type must be one of 'blocking', 'suggestion', 'question', 'nit'.");
        }

        if (request.Side is not (Side.Old or Side.New))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "side must be 'old' or 'new'.");
        }

        if (!IsDefined(request.Author))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "author must be 'human' or 'agent'.");
        }

        if (request.LineStart < 1)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "line_start must be at least 1.");
        }

        if (request.LineEnd < request.LineStart)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "line_end must not be less than line_start.");
        }
    }

    /// <summary>File in the round diff, not binary, side present, lines within the file on that side (FR-024, FR-026).</summary>
    private void ValidateAnchor(NewThread request, Round round, TreeDiff diff)
    {
        var roundText = round.Number.ToString(CultureInfo.InvariantCulture);
        FileDiff? file = null;
        foreach (var candidate in diff.Files)
        {
            if (string.Equals(candidate.Path, request.File, StringComparison.Ordinal))
            {
                file = candidate;
                break;
            }
        }

        if (file is null)
        {
            throw new ReviewException(
                ReviewErrorKind.Invalid,
                $"file '{request.File}' is not in the diff of round {roundText} of review {request.Review.Format()}.");
        }

        if (file.IsBinary)
        {
            throw new ReviewException(ReviewErrorKind.Invalid, $"file '{file.Path}' is binary; threads cannot be created on binary files.");
        }

        if ((file.Status == FileChangeStatus.Added && request.Side == Side.Old)
            || (file.Status == FileChangeStatus.Deleted && request.Side == Side.New))
        {
            var status = file.Status == FileChangeStatus.Added ? "added" : "deleted";
            throw new ReviewException(
                ReviewErrorKind.Invalid,
                $"file '{file.Path}' is {status} in round {roundText}; it has no '{request.Side.ToDbString()}' side.");
        }

        var lines = request.Side == Side.New
            ? BlobLines.Count(repo, git, round.TreeHash, file.Path)
            : BlobLines.Count(repo, git, round.BaseSha + "^{tree}", file.OldPath ?? file.Path);
        if (lines is null)
        {
            throw new ReviewException(
                ReviewErrorKind.Invalid,
                $"file '{file.Path}' has no text content on the '{request.Side.ToDbString()}' side.");
        }

        if (request.LineEnd > lines.Value)
        {
            throw new ReviewException(
                ReviewErrorKind.Invalid,
                $"lines {request.LineStart.ToString(CultureInfo.InvariantCulture)}-{request.LineEnd.ToString(CultureInfo.InvariantCulture)} "
                + $"are outside '{file.Path}' on the '{request.Side.ToDbString()}' side ({lines.Value.ToString(CultureInfo.InvariantCulture)} lines).");
        }
    }

    private static bool IsDefined(ThreadType type) =>
        type is ThreadType.Blocking or ThreadType.Suggestion or ThreadType.Question or ThreadType.Nit;

    private static bool IsDefined(Author author) => author is Author.Human or Author.Agent;

    private static void EnsureNotClosed(ReviewId id, ReviewStatus status)
    {
        if (status == ReviewStatus.Closed)
        {
            throw new ReviewException(ReviewErrorKind.Conflict, $"review {id.Format()} is closed; it cannot be changed.");
        }
    }

    private static ReviewException RoundNotFound(ReviewId id, int round) =>
        new(ReviewErrorKind.NotFound, $"round {round.ToString(CultureInfo.InvariantCulture)} of review {id.Format()} not found.");

    // ---- read internals --------------------------------------------------------------------

    /// <summary>Runs the reads of <paramref name="read"/> in one deferred transaction, so they see one state of the database.</summary>
    private static T InReadTransaction<T>(SqliteConnection connection, Func<T> read)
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

    private static ReviewState LoadState(SqliteConnection connection, Review review) =>
        new(review, ReviewRepository.ListRounds(connection, review.Id), ReviewRepository.ListThreadViews(connection, review.Id));

    /// <summary>The requested rounds in the order given; NotFound for a missing review or round.</summary>
    private Round[] LoadRounds(ReviewId id, params int[] numbers)
    {
        using var connection = store.OpenConnection();
        if (ReviewRepository.FindReview(connection, id) is null)
        {
            throw NotFound(id);
        }

        var rounds = new Round[numbers.Length];
        for (var i = 0; i < numbers.Length; i++)
        {
            rounds[i] = (numbers[i] < 1 ? null : ReviewRepository.FindRound(connection, id, numbers[i]))
                ?? throw RoundNotFound(id, numbers[i]);
        }

        return rounds;
    }

    /// <summary>
    /// Every treeish must resolve to a tree in the object database; otherwise the snapshot was pruned
    /// (refs deleted by close, then gc) and the diff cannot be reproduced (FR-022).
    /// </summary>
    private void EnsureObjectsAvailable(ReviewId id, int round, params string[] treeishes)
    {
        foreach (var treeish in treeishes)
        {
            var result = git.Run(repo.Root, "rev-parse", "-q", "--verify", treeish + "^{tree}");
            if (result.Success)
            {
                continue;
            }

            if (result.ExitCode == 1)
            {
                throw new ReviewException(
                    ReviewErrorKind.NotFound,
                    $"snapshot objects for {id.Format()} round {round.ToString(CultureInfo.InvariantCulture)} are no longer available");
            }

            throw TempIndex.Failure("cannot read the snapshot objects", result.Stderr);
        }
    }

    // ---- submit internals ------------------------------------------------------------------

    private SubmitResult SubmitCore(string summary, string? target, string? tree)
    {
        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new ReviewException(ReviewErrorKind.Invalid, "summary must not be empty.");
        }

        summary = summary.Trim();
        for (var attempt = 1; attempt <= MaxSubmitAttempts; attempt++)
        {
            var prepared = Prepare(summary, target, tree);
            var result = Record(prepared, summary);
            if (result is not null)
            {
                return result;
            }
        }

        throw new ArvException("cannot submit: the review of this branch kept changing during submit; try again.");
    }

    /// <summary>Everything that needs no lock: HEAD, target, base, tree, snapshot commit, file count.</summary>
    private PreparedSubmit Prepare(string summary, string? explicitTarget, string? tree)
    {
        var head = RepoState.GetHead(repo, git);

        Review? existing;
        using (var connection = store.OpenConnection())
        {
            existing = ReviewRepository.FindActiveReview(connection, head.Branch);
        }

        // Cheap early answer; re-checked under the lock.
        if (explicitTarget is not null && existing is not null)
        {
            EnsureSameTarget(existing, explicitTarget);
        }

        var targetName = explicitTarget ?? existing?.TargetBranch ?? DefaultTarget;
        var resolved = RepoState.ResolveTarget(repo, git, targetName);
        var baseSha = RepoState.MergeBase(repo, git, "refs/heads/" + head.Branch, resolved.RefName);

        // After the merge base on purpose: a repository state error beats a snapshot error.
        tree ??= Snapshotter.ComputeTree(repo, git);
        var commit = Snapshotter.CreateCommit(repo, git, tree, head.Sha, summary);
        var files = CountChangedFiles(baseSha, tree);

        return new PreparedSubmit(head, targetName, explicitTarget is not null, baseSha, tree, commit, files);
    }

    /// <summary>
    /// The locked phase. Returns null when the branch's review changed the implied target since
    /// <see cref="Prepare"/>; the caller then prepares again.
    /// </summary>
    private SubmitResult? Record(PreparedSubmit p, string summary)
    {
        using var connection = store.OpenConnection();
        ReviewRepository.BeginImmediate(connection);

        string? writtenRef = null;
        try
        {
            var review = ReviewRepository.FindActiveReview(connection, p.Head.Branch);
            if (p.ExplicitTarget)
            {
                if (review is not null)
                {
                    EnsureSameTarget(review, p.TargetName);
                }
            }
            else if (!string.Equals(review?.TargetBranch ?? DefaultTarget, p.TargetName, StringComparison.Ordinal))
            {
                ReviewRepository.RollbackQuietly(connection);
                return null;
            }

            var now = UtcTimestamp.Format(time.GetUtcNow());
            ReviewId reviewId;
            int number;
            var created = false;
            if (review is not null)
            {
                reviewId = review.Id;
                var latest = ReviewRepository.FindLatestRound(connection, reviewId);
                if (latest is not null
                    && string.Equals(latest.TreeHash, p.Tree, StringComparison.Ordinal)
                    && string.Equals(latest.BaseSha, p.BaseSha, StringComparison.Ordinal))
                {
                    // FR-012: nothing to record, whatever the summary says. The status stays as it is.
                    ReviewRepository.RollbackQuietly(connection);
                    return new SubmitResult(reviewId, latest.Number, p.FilesChanged, Unchanged: true, CreatedReview: false);
                }

                if (review.Status == ReviewStatus.Approved)
                {
                    // FR-015: a new round re-opens an approved review; the old verdict stays in its round.
                    ReviewRepository.UpdateReviewStatus(connection, reviewId, ReviewStatus.Open);
                }

                number = (latest?.Number ?? 0) + 1;
            }
            else
            {
                reviewId = ReviewRepository.InsertReview(connection, p.Head.Branch, p.TargetName, now);
                number = 1;
                created = true;
            }

            ReviewRepository.InsertRound(connection, reviewId, number, p.BaseSha, p.Head.Sha, p.Tree, summary, now);

            var refName = ArvRefs.RoundRef(store.StoreKey, reviewId, number);
            WriteRoundRef(refName, p.Commit);
            writtenRef = refName;

            ReviewRepository.Commit(connection);
            return new SubmitResult(reviewId, number, p.FilesChanged, Unchanged: false, CreatedReview: created);
        }
        catch
        {
            ReviewRepository.RollbackQuietly(connection);
            if (writtenRef is not null)
            {
                DeleteRefQuietly(writtenRef);
            }

            throw;
        }
    }

    /// <summary>
    /// Creates the round ref (R-REF-2). The number is max + 1 under the write lock, so no round row
    /// has it: an existing ref is an orphan this store left behind (a submit that died between the
    /// ref and COMMIT) and is moved with compare-and-swap.
    /// </summary>
    private void WriteRoundRef(string refName, string commit)
    {
        for (var attempt = 0; attempt < MaxSubmitAttempts; attempt++)
        {
            if (ArvRefs.Create(repo, git, refName, commit))
            {
                return;
            }

            var orphan = ArvRefs.TryRead(repo, git, refName);
            if (orphan is not null)
            {
                ArvRefs.Replace(repo, git, refName, commit, orphan);
                return;
            }

            // Deleted between Create and TryRead: try creating again.
        }

        throw new ArvException($"cannot write snapshot ref '{refName}': the ref keeps changing.");
    }

    private void DeleteRefQuietly(string refName)
    {
        try
        {
            ArvRefs.Delete(repo, git, refName);
        }
        catch (ArvException)
        {
            // Best effort (R-CONC-1): an orphan ref is replaced by the next submit of that number.
        }
    }

    /// <summary>Files in the round diff from the base tree to the snapshot tree, without <c>.arv/</c> (FR-034).</summary>
    private int CountChangedFiles(string baseSha, string tree)
    {
        var result = git.RunRaw(
            repo.Root,
            null,
            "-c", "core.quotepath=off", "diff-tree", "-r", "-z", "-M", "-l0", "--raw", "--numstat",
            baseSha + "^{tree}", tree);
        if (!result.Success)
        {
            throw TempIndex.Failure("cannot diff the snapshot", result.Stderr);
        }

        var count = 0;
        foreach (var entry in RawDiffParser.Parse(result.Stdout))
        {
            if (!IsArvPath(entry.Path) && (entry.OldPath is null || !IsArvPath(entry.OldPath)))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsArvPath(string path) =>
        string.Equals(path, ArvStore.DirectoryName, StringComparison.Ordinal)
        || path.StartsWith(ArvStore.DirectoryName + "/", StringComparison.Ordinal);

    private static void EnsureSameTarget(Review review, string target)
    {
        if (!string.Equals(review.TargetBranch, target, StringComparison.Ordinal))
        {
            throw new ReviewException(
                ReviewErrorKind.Conflict,
                $"review {review.Id.Format()} targets '{review.TargetBranch}'; close it to change the target to '{target}'.");
        }
    }

    private static ReviewException NotFound(ReviewId id) =>
        new(ReviewErrorKind.NotFound, $"review {id.Format()} not found.");

    private sealed record PreparedSubmit(
        HeadState Head,
        string TargetName,
        bool ExplicitTarget,
        string BaseSha,
        string Tree,
        string Commit,
        int FilesChanged);
}
