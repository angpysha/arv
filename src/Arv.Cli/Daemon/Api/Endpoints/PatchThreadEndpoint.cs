using System.Text.Json;
using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>PATCH /api/threads/{id}</c>: <c>status</c> and/or <c>is_lesson</c>, both validated before anything is written; responds with the thread.</summary>
internal static class PatchThreadEndpoint
{
    public const string Route = "/api/threads/{id}";

    private const string StatusKey = "status";
    private const string LessonKey = "is_lesson";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Patch, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var threadId = ApiRequests.ThreadIdFrom(args[0]);
        ThreadStatus? status = null;
        bool? lesson = null;

        using (var doc = await ApiRequests.ReadObjectAsync(ctx).ConfigureAwait(false))
        {
            // Both values are validated before anything is written.
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, StatusKey, StringComparison.Ordinal))
                {
                    if (status is not null)
                    {
                        throw ApiErrors.InvalidRequest($"key '{StatusKey}' is given more than once.");
                    }

                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        throw ApiErrors.InvalidRequest("status must be 'open' or 'resolved'.");
                    }

                    status = ApiRequests.ParseThreadStatus(property.Value.GetString());
                }
                else if (string.Equals(property.Name, LessonKey, StringComparison.Ordinal))
                {
                    if (lesson is not null)
                    {
                        throw ApiErrors.InvalidRequest($"key '{LessonKey}' is given more than once.");
                    }

                    lesson = property.Value.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => throw ApiErrors.InvalidRequest("is_lesson must be true or false."),
                    };
                }
                else
                {
                    throw ApiErrors.InvalidRequest(
                        $"unknown key '{property.Name}'; allowed keys are '{StatusKey}' and '{LessonKey}'.");
                }
            }
        }

        if (status is null && lesson is null)
        {
            throw ApiErrors.InvalidRequest($"at least one of '{StatusKey}', '{LessonKey}' is required.");
        }

        var service = options.CreateService();
        if (status is { } s)
        {
            service.SetThreadStatus(threadId, s);
        }

        if (lesson is { } l)
        {
            service.SetLesson(threadId, l);
        }

        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToThreadDto(service.GetThread(threadId), options), ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }
}
