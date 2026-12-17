using Arv.Cli.Daemon.Api.Endpoints;

namespace Arv.Cli.Daemon.Api;

/// <summary>GET routes of docs/plan.md §4.4 (task T014, contracts/rest-api.md "Ендпоінти"); one file per route in <c>Endpoints/</c>.</summary>
/// <remarks>
/// Each request gets its own <see cref="Arv.Core.Reviews.ReviewService"/> (FR-014). Path values are
/// parsed review id first, then round, so a bad review id wins over a bad round. Core
/// <c>ReviewException</c>s propagate to the host's error middleware (NotFound → 404 and so on).
/// HEAD is served by the same handlers (the router maps it to GET; the server drops the body).
/// </remarks>
internal static class ReviewReadEndpoints
{
    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);

        ListReviewsEndpoint.Map(router, options);
        GetReviewEndpoint.Map(router, options);
        GetRoundDiffEndpoint.Map(router, options);
        GetRoundFileEndpoint.Map(router, options);
        GetInterdiffEndpoint.Map(router, options);
        ListLessonsEndpoint.Map(router, options);
    }
}
