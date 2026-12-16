using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>GET /api/reviews/{id}/rounds/{n}/diff</c>: the round's diff against its base.</summary>
internal static class GetRoundDiffEndpoint
{
    public const string Route = "/api/reviews/{id}/rounds/{n}/diff";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Get, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var id = ApiRequests.ReviewIdFrom(args[0]);
        var round = ApiRequests.RoundFrom(args[1]);
        var diff = options.CreateService().GetRoundDiff(id, round);
        return ApiErrors.WriteJsonAsync(
            ctx, StatusCodes.Status200OK, ApiMapper.ToDto(id, null, round, diff), ApiJsonContext.Default.DiffDto);
    }
}
