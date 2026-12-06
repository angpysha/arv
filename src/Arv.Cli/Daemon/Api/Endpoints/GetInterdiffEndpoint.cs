using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>GET /api/reviews/{id}/diff?from=&amp;to=</c>: the interdiff between two rounds.</summary>
internal static class GetInterdiffEndpoint
{
    public const string Route = "/api/reviews/{id}/diff";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Get, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var id = ApiRequests.ReviewIdFrom(args[0]);
        var from = ApiRequests.RequiredRoundQuery(ctx, "from");
        var to = ApiRequests.RequiredRoundQuery(ctx, "to");
        var diff = options.CreateService().GetInterdiff(id, from, to);
        return ApiErrors.WriteJsonAsync(
            ctx, StatusCodes.Status200OK, ApiMapper.ToDto(id, from, to, diff), ApiJsonContext.Default.DiffDto);
    }
}
