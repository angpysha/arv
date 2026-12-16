using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>POST /api/reviews/{id}/threads</c>: a new thread by <c>human</c>; 201 with <c>Location</c>.</summary>
internal static class CreateThreadEndpoint
{
    public const string Route = "/api/reviews/{id}/threads";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Post, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var reviewId = ApiRequests.ReviewIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.CreateThreadRequest).ConfigureAwait(false);
        var side = ApiRequests.ParseSide(req.Side);
        var type = ApiRequests.ParseThreadType(req.Type);

        var view = options.CreateService().CreateThread(
            new NewThread(reviewId, req.Round, req.File, side, req.LineStart, req.LineEnd, type, req.Body, Author.Human));

        ctx.Response.Headers.Location = "/api/threads/" + view.Thread.Id.Format();
        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status201Created, ApiMapper.ToThreadDto(view, options), ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }
}
