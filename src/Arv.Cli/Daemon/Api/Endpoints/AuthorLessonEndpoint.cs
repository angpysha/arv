using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary>
/// <c>POST /api/threads/{id}/lesson</c> (specs/007-lessons/contracts/rest-api.md, US5): the human writes the lesson
/// of a marked thread, or names an existing lesson it repeats, and it is approved at once; a pending proposal of the
/// agent becomes superseded. Responds with the thread.
/// </summary>
internal static class AuthorLessonEndpoint
{
    public const string Route = "/api/threads/{id}/lesson";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Post, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var threadId = ApiRequests.ThreadIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.AuthorLessonRequest).ConfigureAwait(false);
        var lessons = options.CreateLessons();
        if (req.Repeats is not null && req.Title is null && req.Body is null)
        {
            lessons.AuthorRepeatAndApprove(threadId, req.Repeats);
        }
        else if (req.Repeats is null && req.Title is not null && req.Body is not null)
        {
            lessons.AuthorAndApprove(threadId, req.Title, req.Body);
        }
        else
        {
            throw ApiErrors.InvalidRequest("give 'title' and 'body' together, or 'repeats' alone.");
        }

        await ApiErrors.WriteJsonAsync(
                ctx,
                StatusCodes.Status200OK,
                ApiMapper.ToThreadDto(options.CreateService().GetThread(threadId), options),
                ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }
}
