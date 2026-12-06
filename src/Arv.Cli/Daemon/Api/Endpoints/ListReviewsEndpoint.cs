using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>GET /api/reviews</c>: every review of the repository.</summary>
internal static class ListReviewsEndpoint
{
    public const string Route = "/api/reviews";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Get, Route, (ctx, _) => HandleAsync(ctx, options));

    public static Task HandleAsync(HttpContext ctx, DaemonOptions options)
    {
        var list = options.CreateService().List();
        return ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(list), ApiJsonContext.Default.ReviewListDto);
    }
}
