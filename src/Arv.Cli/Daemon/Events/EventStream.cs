using Arv.Cli.Daemon.Api;

namespace Arv.Cli.Daemon.Events;

/// <summary><c>GET /api/events</c> (task T018).</summary>
internal static class EventStream
{
    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);
    }
}
