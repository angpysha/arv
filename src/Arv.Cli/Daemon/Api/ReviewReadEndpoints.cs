using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api;

/// <summary>GET routes of docs/plan.md §4.4 (task T014, contracts/rest-api.md "Ендпоінти").</summary>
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

        router.Map(HttpMethods.Get, "/api/reviews", (ctx, _) =>
        {
            var list = options.CreateService().List();
            return ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(list), ApiJsonContext.Default.ReviewListDto);
        });

        router.Map(HttpMethods.Get, "/api/reviews/{id}", (ctx, args) =>
        {
            var id = ApiRequests.ReviewIdFrom(args[0]);
            var state = options.CreateService().Get(id);
            return ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(state), ApiJsonContext.Default.ReviewStateDto);
        });

        router.Map(HttpMethods.Get, "/api/reviews/{id}/rounds/{n}/diff", (ctx, args) =>
        {
            var id = ApiRequests.ReviewIdFrom(args[0]);
            var round = ApiRequests.RoundFrom(args[1]);
            var diff = options.CreateService().GetRoundDiff(id, round);
            return ApiErrors.WriteJsonAsync(
                ctx, StatusCodes.Status200OK, ApiMapper.ToDto(id, null, round, diff), ApiJsonContext.Default.DiffDto);
        });

        router.Map(HttpMethods.Get, "/api/reviews/{id}/rounds/{n}/file", (ctx, args) =>
        {
            var id = ApiRequests.ReviewIdFrom(args[0]);
            var round = ApiRequests.RoundFrom(args[1]);
            var path = ApiRequests.RequiredQuery(ctx, "path");
            var text = options.CreateService().GetRoundFile(id, round, path);
            return ApiErrors.WriteJsonAsync(
                ctx, StatusCodes.Status200OK, new FileContentDto(id.Format(), round, path, text), ApiJsonContext.Default.FileContentDto);
        });

        router.Map(HttpMethods.Get, "/api/reviews/{id}/diff", (ctx, args) =>
        {
            var id = ApiRequests.ReviewIdFrom(args[0]);
            var from = ApiRequests.RequiredRoundQuery(ctx, "from");
            var to = ApiRequests.RequiredRoundQuery(ctx, "to");
            var diff = options.CreateService().GetInterdiff(id, from, to);
            return ApiErrors.WriteJsonAsync(
                ctx, StatusCodes.Status200OK, ApiMapper.ToDto(id, from, to, diff), ApiJsonContext.Default.DiffDto);
        });
    }
}
