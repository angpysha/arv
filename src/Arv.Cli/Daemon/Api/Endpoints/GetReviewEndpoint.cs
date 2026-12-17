using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>GET /api/reviews/{id}</c>: the review's state.</summary>
internal static class GetReviewEndpoint
{
    public const string Route = "/api/reviews/{id}";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Get, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var id = ApiRequests.ReviewIdFrom(args[0]);
        var state = options.CreateService().Get(id);
        var lessons = options.CreateLessons().Current(state.Review.Id);
        return ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(state, lessons), ApiJsonContext.Default.ReviewStateDto);
    }
}
