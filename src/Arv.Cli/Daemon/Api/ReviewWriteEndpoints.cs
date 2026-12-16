using Arv.Cli.Daemon.Api.Endpoints;

namespace Arv.Cli.Daemon.Api;

/// <summary>
/// POST/PATCH routes of docs/plan.md §4.4 (task T016, contracts/rest-api.md); one file per route in
/// <c>Endpoints/</c>. The author is always <c>human</c>. Path ids are parsed before the body is read; the
/// Host/Origin/Content-Type guards run earlier in <see cref="RequestGuards"/>; core rejections are mapped by
/// the host's error middleware.
/// </summary>
internal static class ReviewWriteEndpoints
{
    public static void Map(ApiRouter router, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(options);

        CreateThreadEndpoint.Map(router, options);
        AddCommentEndpoint.Map(router, options);
        PatchThreadEndpoint.Map(router, options);
        SetVerdictEndpoint.Map(router, options);
        ApproveLessonEndpoint.Map(router, options);
        RejectLessonEndpoint.Map(router, options);
        AuthorLessonEndpoint.Map(router, options);
    }
}
