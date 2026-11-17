using System.Text.Json;
using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api;

/// <summary>
/// POST/PATCH routes of docs/plan.md §4.4 (task T016, contracts/rest-api.md). The author is always
/// <c>human</c>. Path ids are parsed before the body is read; the Host/Origin/Content-Type guards run
/// earlier in <see cref="RequestGuards"/>; core rejections are mapped by the host's error middleware.
/// </summary>
internal static class ReviewWriteEndpoints
{
    private const string StatusKey = "status";
    private const string LessonKey = "is_lesson";

    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);

        router.Map(HttpMethods.Post, "/api/reviews/{id}/threads", (ctx, args) => CreateThreadAsync(ctx, args, options));
        router.Map(HttpMethods.Post, "/api/threads/{id}/comments", (ctx, args) => AddCommentAsync(ctx, args, options));
        router.Map(HttpMethods.Patch, "/api/threads/{id}", (ctx, args) => PatchThreadAsync(ctx, args, options));
        router.Map(HttpMethods.Post, "/api/reviews/{id}/rounds/{n}/verdict", (ctx, args) => SetVerdictAsync(ctx, args, options));
    }

    private static async Task CreateThreadAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var reviewId = ApiRequests.ReviewIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.CreateThreadRequest).ConfigureAwait(false);
        var side = ApiRequests.ParseSide(req.Side);
        var type = ApiRequests.ParseThreadType(req.Type);

        var view = options.CreateService().CreateThread(
            new NewThread(reviewId, req.Round, req.File, side, req.LineStart, req.LineEnd, type, req.Body, Author.Human));

        ctx.Response.Headers.Location = "/api/threads/" + view.Thread.Id.Format();
        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status201Created, ApiMapper.ToDto(view), ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }

    private static async Task AddCommentAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var threadId = ApiRequests.ThreadIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.CreateCommentRequest).ConfigureAwait(false);

        var comment = options.CreateService().AddComment(threadId, Author.Human, req.Body);

        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status201Created, ApiMapper.ToDto(comment), ApiJsonContext.Default.CommentDto)
            .ConfigureAwait(false);
    }

    private static async Task PatchThreadAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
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

        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(service.GetThread(threadId)), ApiJsonContext.Default.ThreadDto)
            .ConfigureAwait(false);
    }

    private static async Task SetVerdictAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var reviewId = ApiRequests.ReviewIdFrom(args[0]);
        var round = ApiRequests.RoundFrom(args[1]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.VerdictRequest).ConfigureAwait(false);
        var verdict = ApiRequests.ParseVerdict(req.Verdict);

        var service = options.CreateService();
        service.SetVerdict(reviewId, round, verdict, req.Note);

        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status200OK, ApiMapper.ToDto(service.Get(reviewId)), ApiJsonContext.Default.ReviewStateDto)
            .ConfigureAwait(false);
    }
}
