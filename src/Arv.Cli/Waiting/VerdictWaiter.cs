using System.Diagnostics;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Arv.Cli.Waiting;

/// <summary>Outcome of <see cref="VerdictWaiter.Wait"/>: the last state read and whether the deadline passed first.</summary>
public sealed record WaitOutcome(ReviewState State, bool TimedOut);

/// <summary>
/// Blocks until the latest round of a review has a verdict or the review is closed
/// (specs/005-agent-cli research R-WAIT-1…3). It watches <c>PRAGMA data_version</c> on a connection of
/// its own: the value changes only when another connection commits, so the state is re-read only
/// then. Nothing is written to the database or git.
/// </summary>
public sealed class VerdictWaiter
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    private readonly ArvStore store;
    private readonly ReviewService service;

    public VerdictWaiter(ArvStore store, ReviewService service)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.service = service ?? throw new ArgumentNullException(nameof(service));
    }

    /// <summary>How often the change counter is polled (250 ms; tests may shorten it).</summary>
    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>A state that ends the wait: the review is closed or its latest round has a verdict.</summary>
    public static bool IsDecided(ReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Review.Status == ReviewStatus.Closed
            || (state.Rounds.Count > 0 && state.Rounds[^1].Verdict != Verdict.Pending);
    }

    /// <summary>
    /// Waits for <paramref name="id"/> up to <paramref name="timeout"/>; <see cref="TimeSpan.Zero"/> checks once.
    /// <paramref name="initial"/> is the state the caller already read, so the review is loaded once at start.
    /// <paramref name="cancellation"/> (010, MCP <c>notifications/cancelled</c>) ends the wait within one poll
    /// interval with <see cref="OperationCanceledException"/>.
    /// </summary>
    public WaitOutcome Wait(ReviewId id, ReviewState initial, TimeSpan timeout, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(initial);
        cancellation.ThrowIfCancellationRequested();
        if (IsDecided(initial) || timeout <= TimeSpan.Zero)
        {
            return new WaitOutcome(initial, TimedOut: !IsDecided(initial));
        }

        var start = Stopwatch.GetTimestamp();
        var state = initial;
        using var watch = store.OpenConnection();
        long? version = TryReadVersion(watch);

        // A commit between the caller's read and the first counter read would be missed: re-read once.
        state = TryGet(id) ?? state;
        while (!IsDecided(state))
        {
            var remaining = timeout - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero)
            {
                // Last look at the deadline, so a verdict written in the final moments is not lost.
                state = TryGet(id) ?? state;
                return new WaitOutcome(state, TimedOut: !IsDecided(state));
            }

            var delay = remaining < PollInterval ? remaining : PollInterval;
            if (cancellation.CanBeCanceled)
            {
                cancellation.WaitHandle.WaitOne(delay);
                cancellation.ThrowIfCancellationRequested();
            }
            else
            {
                Thread.Sleep(delay);
            }

            var current = TryReadVersion(watch);
            if (current is null || version is null || current != version)
            {
                // Unknown (busy) or changed: re-read; on a busy read keep the old state and try again.
                var fresh = TryGet(id);
                if (fresh is not null)
                {
                    state = fresh;
                    version = current;
                }
            }
        }

        return new WaitOutcome(state, TimedOut: false);
    }

    private static long? TryReadVersion(SqliteConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA data_version";
            return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (SqliteException ex) when (IsTransient(ex))
        {
            return null;
        }
    }

    private ReviewState? TryGet(ReviewId id)
    {
        try
        {
            return service.Get(id);
        }
        catch (SqliteException ex) when (IsTransient(ex))
        {
            return null;
        }
    }

    private static bool IsTransient(SqliteException ex) =>
        ex.SqliteErrorCode is SqliteBusy or SqliteLocked;
}
