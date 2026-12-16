using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>POST /api/reviews/{id}/rounds/{n}/verdict</c>: the human verdict; responds with the review's state.</summary>
internal static class SetVerdictEndpoint
{
    public const string Route = "/api/reviews/{id}/rounds/{n}/verdict";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Post, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var reviewId = ApiRequests.ReviewIdFrom(args[0]);
        var round = ApiRequests.RoundFrom(args[1]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.VerdictRequest).ConfigureAwait(false);
        var verdict = ApiRequests.ParseVerdict(req.Verdict);

        var service = options.CreateService();
        service.SetVerdict(reviewId, round, verdict, req.Note);

        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(service.Get(reviewId), options.CreateLessons().Current(reviewId)), ApiJsonContext.Default.ReviewStateDto)
            .ConfigureAwait(false);
    }
}
