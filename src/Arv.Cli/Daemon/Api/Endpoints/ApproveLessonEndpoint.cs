using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary>
/// <c>POST /api/threads/{id}/lesson/approve</c> (specs/007-lessons/contracts/rest-api.md): approves the pending
/// lesson proposal, with the human's title and text when both are given; responds with the thread. A lesson file
/// that cannot be written is a 500 and leaves the proposal pending.
/// </summary>
internal static class ApproveLessonEndpoint
{
    public const string Route = "/api/threads/{id}/lesson/approve";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Post, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var threadId = ApiRequests.ThreadIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.ApproveLessonRequest).ConfigureAwait(false);
        if ((req.Title is null) != (req.Body is null))
        {
            throw ApiErrors.InvalidRequest("'title' and 'body' must be given together, or neither.");
        }

        options.CreateLessons().Approve(threadId, req.Title, req.Body);

        await ApiErrors.WriteJsonAsync(
                ctx,
                StatusCodes.Status200OK,
                ApiMapper.ToThreadDto(options.CreateService().GetThread(threadId), options),
                ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }
}
