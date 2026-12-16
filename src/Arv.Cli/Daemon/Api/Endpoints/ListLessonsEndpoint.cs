using Arv.Core.Lessons;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary>
/// <c>GET /api/lessons</c> (specs/007-lessons/contracts/rest-api.md): every readable lesson file in the order of
/// <c>arv lesson list</c>, with its occurrences, and the files that were skipped. Files are read on every request,
/// so hand edits show up on the next read.
/// </summary>
internal static class ListLessonsEndpoint
{
    public const string Route = "/api/lessons";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Get, Route, (ctx, _) => HandleAsync(ctx, options));

    public static Task HandleAsync(HttpContext ctx, DaemonOptions options)
    {
        var catalog = new LessonDirectory(options.Repo.Root).List();
        return ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(catalog), ApiJsonContext.Default.LessonListDto);
    }
}
