using Arv.Core.Reviews;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api.Endpoints;

/// <summary><c>POST /api/threads/{id}/comments</c>: a comment by <c>human</c>; 201.</summary>
internal static class AddCommentEndpoint
{
    public const string Route = "/api/threads/{id}/comments";

    public static void Map(ApiRouter router, DaemonOptions options) =>
        router.Map(HttpMethods.Post, Route, (ctx, args) => HandleAsync(ctx, args, options));

    public static async Task HandleAsync(HttpContext ctx, IReadOnlyList<string> args, DaemonOptions options)
    {
        var threadId = ApiRequests.ThreadIdFrom(args[0]);
        var req = await ApiRequests.ReadJsonAsync(ctx, ApiJsonContext.Default.CreateCommentRequest).ConfigureAwait(false);

        var comment = options.CreateService().AddComment(threadId, Author.Human, req.Body);

        await ApiErrors.WriteJsonAsync(ctx, StatusCodes.Status201Created, ApiMapper.ToDto(comment), ApiJsonContext.Default.CommentDto)
            .ConfigureAwait(false);
    }
}
