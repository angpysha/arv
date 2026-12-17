using System.Threading.Channels;
using Arv.Cli.Daemon.Api;
using Arv.Core.Lessons;
using Arv.Core.Reviews;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Arv.Cli.Daemon.Events;

/// <summary>One event stream's view of the hub: frames to write and the way to leave.</summary>
internal sealed class EventSubscription : IDisposable
{
    private readonly EventHub hub;

    internal EventSubscription(EventHub hub, Channel<string> channel)
    {
        this.hub = hub;
        Channel = channel;
    }

    internal Channel<string> Channel { get; }

    /// <summary>Complete <c>event:</c>/<c>data:</c> frames; completes when the hub stops or drops a slow subscriber.</summary>
    public ChannelReader<string> Frames => Channel.Reader;

    public void Dispose() => hub.Unsubscribe(this);
}

/// <summary>
/// Polls the store for changes and fans frames out to subscribers (research R-SSE-1, R-SQL-DV-1):
/// one background loop calls <see cref="StoreChangeFeed.Poll"/> every <see cref="DaemonOptions.PollInterval"/>
/// and writes each frame into every subscriber's bounded channel (128). A subscriber whose channel is full
/// is disconnected, so neither the loop nor REST requests wait for a slow client.
/// </summary>
internal sealed partial class EventHub : IHostedService, IDisposable
{
    public const int SubscriberCapacity = 128;

    private readonly DaemonOptions options;
    private readonly ILogger logger;
    private readonly Lock gate = new();
    private readonly List<EventSubscription> subscribers = [];
    private readonly CancellationTokenSource stopping = new();
    private StoreChangeFeed? feed;
    private Task? loop;
    private bool stopped;

    public EventHub(DaemonOptions options, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        this.options = options;
        this.logger = logger;

        // The baseline is taken when the host resolves its hosted services, i.e. before Kestrel accepts
        // the first request: every change committed after a subscriber's 'ready' is diffed by a later poll.
        feed = new StoreChangeFeed(options.Store);
    }

    public static void Register(IServiceCollection services, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.AddSingleton(sp => new EventHub(
            options, sp.GetRequiredService<ILoggerFactory>().CreateLogger("arv.events")));
        services.AddHostedService(sp => sp.GetRequiredService<EventHub>());
    }

    /// <summary>
    /// Registers a subscriber. Frames of every poll that starts after this call reach it, so the caller
    /// writes <c>ready</c> only after subscribing. After the hub stopped the channel is already completed.
    /// </summary>
    public EventSubscription Subscribe()
    {
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(SubscriberCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
        });
        var subscription = new EventSubscription(this, channel);
        lock (gate)
        {
            if (stopped)
            {
                channel.Writer.TryComplete();
            }
            else
            {
                subscribers.Add(subscription);
            }
        }

        return subscription;
    }

    internal void Unsubscribe(EventSubscription subscription)
    {
        lock (gate)
        {
            subscribers.Remove(subscription);
        }

        subscription.Channel.Writer.TryComplete();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        loop = Task.Run(() => RunAsync(stopping.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await stopping.CancelAsync().ConfigureAwait(false);
        if (loop is not null)
        {
            await loop.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        CompleteAll();
    }

    public void Dispose()
    {
        stopping.Cancel();
        CompleteAll();
        try
        {
            loop?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // The loop already logged whatever failed.
        }

        lock (gate)
        {
            feed?.Dispose();
            feed = null;
        }

        stopping.Dispose();
    }

    private void CompleteAll()
    {
        EventSubscription[] all;
        lock (gate)
        {
            stopped = true;
            all = [.. subscribers];
            subscribers.Clear();
        }

        foreach (var subscription in all)
        {
            subscription.Channel.Writer.TryComplete();
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(options.PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                PollOnce();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
        finally
        {
            lock (gate)
            {
                feed?.Dispose();
                feed = null;
            }
        }
    }

    private void PollOnce()
    {
        IReadOnlyList<StoreChange> changes;
        try
        {
            var current = feed;
            if (current is null)
            {
                return;
            }

            changes = current.Poll();
        }
#pragma warning disable CA1031 // A failed poll (busy database, I/O) is retried on the next tick.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogPollFailed(logger, ex);
            return;
        }

        if (changes.Count == 0)
        {
            return;
        }

        var frames = new string[changes.Count];
        for (var i = 0; i < changes.Count; i++)
        {
            frames[i] = ToFrame(changes[i]);
        }

        Broadcast(frames);
    }

    private void Broadcast(string[] frames)
    {
        List<EventSubscription>? dropped = null;
        lock (gate)
        {
            foreach (var subscription in subscribers)
            {
                foreach (var frame in frames)
                {
                    if (!subscription.Channel.Writer.TryWrite(frame))
                    {
                        (dropped ??= []).Add(subscription);
                        break;
                    }
                }
            }

            if (dropped is not null)
            {
                foreach (var subscription in dropped)
                {
                    subscribers.Remove(subscription);
                }
            }
        }

        if (dropped is not null)
        {
            foreach (var subscription in dropped)
            {
                subscription.Channel.Writer.TryComplete();
            }

            LogDropped(logger, dropped.Count);
        }
    }

    /// <summary><c>event: &lt;name&gt;\ndata: &lt;json&gt;\n\n</c> with <c>\n</c> on every OS (contracts/events.md).</summary>
    internal static string ToFrame(StoreChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var review = change.Review.Format();
        var (name, json) = change.Kind switch
        {
            StoreChangeKind.ReviewStatus => ("review.updated", System.Text.Json.JsonSerializer.Serialize(
                new ReviewUpdatedEvent(review, change.ReviewStatus!.Value.ToDbString()),
                ApiJsonContext.Default.ReviewUpdatedEvent)),
            StoreChangeKind.RoundCreated => ("round.created", System.Text.Json.JsonSerializer.Serialize(
                new RoundCreatedEvent(review, change.Round!.Value),
                ApiJsonContext.Default.RoundCreatedEvent)),
            StoreChangeKind.VerdictChanged => ("verdict.changed", System.Text.Json.JsonSerializer.Serialize(
                new VerdictChangedEvent(review, change.Round!.Value, change.Verdict!.Value.ToDbString()),
                ApiJsonContext.Default.VerdictChangedEvent)),
            StoreChangeKind.ThreadUpdated => ("thread.updated", System.Text.Json.JsonSerializer.Serialize(
                new ThreadUpdatedEvent(review, change.Thread!.Value.Format(), change.ThreadStatus!.Value.ToDbString(), change.IsLesson!.Value),
                ApiJsonContext.Default.ThreadUpdatedEvent)),
            StoreChangeKind.CommentCreated => ("comment.created", System.Text.Json.JsonSerializer.Serialize(
                new CommentCreatedEvent(review, change.Thread!.Value.Format(), change.Comment!.Value),
                ApiJsonContext.Default.CommentCreatedEvent)),
            StoreChangeKind.LessonUpdated => ("lesson.updated", System.Text.Json.JsonSerializer.Serialize(
                new LessonUpdatedEvent(review, change.Thread!.Value.Format(), change.LessonStatus!.Value.ToDbString()),
                ApiJsonContext.Default.LessonUpdatedEvent)),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change.Kind, "unknown change kind"),
        };
        return "event: " + name + "\ndata: " + json + "\n\n";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "polling the store for events failed; retrying")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "disconnected {Count} slow event subscriber(s)")]
    private static partial void LogDropped(ILogger logger, int count);
}
