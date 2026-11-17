namespace Arv.Cli.Daemon.Api;

/// <summary>POST/PATCH routes of docs/plan.md §4.4 (task T016).</summary>
internal static class ReviewWriteEndpoints
{
    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);
    }
}
