namespace Arv.Cli.Daemon.Api;

/// <summary>GET routes of docs/plan.md §4.4 (task T014).</summary>
internal static class ReviewReadEndpoints
{
    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);
    }
}
