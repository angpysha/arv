using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary>
/// <c>POST /api/threads/{id}/lesson/reject</c> (specs/007-lessons/contracts/rest-api.md): rejects the pending
/// lesson proposal with a note for the agent; responds with the thread.
/// </summary>
internal static class RejectLessonEndpoint
{
    public const string Route = "/api/threads/{id}/lesson/reject";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Post, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var threadId = ApiRequests.ThreadIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.RejectLessonRequest).ConfigureAwait(false);

        options.CreateLessons().Reject(threadId, req.Note);

        await ApiErrors.WriteJsonAsync(
                ctx,
                StatusCodes.Status200OK,
                ApiMapper.ToThreadDto(options.CreateService().GetThread(threadId), options),
                ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }
}
