using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>GET /api/reviews/{id}/rounds/{n}/file?path=</c>: one file's text in the round's snapshot.</summary>
internal static class GetRoundFileEndpoint
{
    public const string Route = "/api/reviews/{id}/rounds/{n}/file";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Get, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var id = ApiRequests.ReviewIdFrom(args[0]);
        var round = ApiRequests.RoundFrom(args[1]);
        var path = ApiRequests.RequiredQuery(ctx, "path");
        var text = options.CreateService().GetRoundFile(id, round, path);
        return ApiErrors.WriteJsonAsync(
            ctx, StatusCodes.Status200OK, new FileContentDto(id.Format(), round, path, text), ApiJsonContext.Default.FileContentDto);
    }
}
