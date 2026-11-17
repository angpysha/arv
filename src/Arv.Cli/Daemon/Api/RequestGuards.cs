using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Arv.Cli.Daemon.Api;

/// <summary>
/// Local-first guards (FR-035…FR-037, research R-HOST-3), run before anything else:
/// <list type="bullet">
/// <item><c>Host</c> must be <c>127.0.0.1:&lt;port&gt;</c> or <c>localhost:&lt;port&gt;</c> (DNS rebinding) → 400 <c>bad_host</c>.</item>
/// <item>A write with an <c>Origin</c> other than the daemon itself → 403 <c>forbidden_origin</c>.</item>
/// <item><c>POST</c>/<c>PATCH</c> under <c>/api</c> without <c>application/json</c> → 415.</item>
/// </list>
/// The port compared is the local port of the connection, so the check needs no start-up state.
/// </summary>
internal static class RequestGuards
{
    public static Task InvokeAsync(HttpContext ctx, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(next);
        var port = ctx.Connection.LocalPort;
        var request = ctx.Request;

        if (!IsAllowedHost(request.Host, port))
        {
            return ApiErrors.WriteAsync(ctx, StatusCodes.Status400BadRequest, "bad_host",
                $"host '{request.Host.Value}' is not allowed; use 127.0.0.1:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        }

        var method = request.Method;
        if (IsWrite(method))
        {
            var origin = request.Headers.Origin;
            if (origin.Count > 0 && !(origin.Count == 1 && IsAllowedOrigin(origin[0], port)))
            {
                return ApiErrors.WriteAsync(ctx, StatusCodes.Status403Forbidden, "forbidden_origin",
                    $"origin '{origin}' may not change data in this daemon.");
            }

            if ((HttpMethods.IsPost(method) || HttpMethods.IsPatch(method))
                && DaemonHost.IsApiPath(request.Path)
                && !IsJson(request.ContentType))
            {
                return ApiErrors.WriteAsync(ctx, StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type",
                    "request body must be sent with Content-Type: application/json.");
            }
        }

        return next(ctx);
    }

    internal static bool IsAllowedHost(HostString host, int port) =>
        host.HasValue
        && host.Port == port
        && IsLoopbackName(host.Host);

    internal static bool IsAllowedOrigin(string? origin, int port)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            && uri.Port == port
            && IsLoopbackName(uri.Host)
            && uri.AbsolutePath == "/"
            && string.IsNullOrEmpty(uri.Query)
            && origin!.EndsWith(":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static bool IsLoopbackName(string name) =>
        string.Equals(name, "127.0.0.1", StringComparison.Ordinal)
        || string.Equals(name, "localhost", StringComparison.OrdinalIgnoreCase);

    private static bool IsWrite(string method) =>
        !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));

    private static bool IsJson(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed)
        && parsed.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase);
}
