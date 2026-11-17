using System.Text;
using Arv.Cli.Daemon.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Arv.Cli.Daemon.Events;

/// <summary>
/// <c>GET /api/events</c> (contracts/events.md, research R-SSE-1): <c>retry: 2000</c>, then <c>ready</c>,
/// then the hub's frames as they come, a <c>: ping</c> comment after <see cref="DaemonOptions.PingInterval"/>
/// of silence. Frames use <c>\n</c> on every OS and are flushed one by one. The stream ends when the client
/// leaves, the daemon stops (<c>ApplicationStopping</c>, so shutdown does not wait for open streams) or the
/// hub drops the subscriber.
/// </summary>
internal static class EventStream
{
    private static readonly byte[] Preamble = Encoding.UTF8.GetBytes("retry: 2000\n\nevent: ready\ndata: {}\n\n");
    private static readonly byte[] Ping = Encoding.UTF8.GetBytes(": ping\n\n");

    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);
        router.Map(HttpMethods.Get, "/api/events", (ctx, _) => StreamAsync(ctx, options));
    }

    private static async Task StreamAsync(HttpContext ctx, DaemonOptions options)
    {
        var hub = ctx.RequestServices.GetRequiredService<EventHub>();
        var lifetime = ctx.RequestServices.GetRequiredService<IHostApplicationLifetime>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, lifetime.ApplicationStopping);
        var token = cts.Token;

        ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";

        // Subscribe before 'ready': every change committed after 'ready' is then in a later poll's frames.
        using var subscription = hub.Subscribe();
        var body = ctx.Response.Body;
        try
        {
            await ctx.Response.StartAsync(token).ConfigureAwait(false);
            if (HttpMethods.IsHead(ctx.Request.Method))
            {
                return;
            }

            await body.WriteAsync(Preamble, token).ConfigureAwait(false);
            await body.FlushAsync(token).ConfigureAwait(false);

            var frames = subscription.Frames;
            while (true)
            {
                bool available;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    wait.CancelAfter(options.PingInterval);
                    try
                    {
                        available = await frames.WaitToReadAsync(wait.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        await body.WriteAsync(Ping, token).ConfigureAwait(false);
                        await body.FlushAsync(token).ConfigureAwait(false);
                        continue;
                    }
                }

                if (!available)
                {
                    return;
                }

                while (frames.TryRead(out var frame))
                {
                    await body.WriteAsync(Encoding.UTF8.GetBytes(frame), token).ConfigureAwait(false);
                    await body.FlushAsync(token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Client gone or daemon stopping: end the response cleanly.
        }
        catch (IOException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // The connection broke while writing.
        }
    }
}
