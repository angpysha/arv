using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon.Api;

/// <summary>Handler of one API route; <paramref name="args"/> are the <c>{…}</c> segments in template order.</summary>
internal delegate Task ApiHandler(HttpContext ctx, IReadOnlyList<string> args);

/// <summary>
/// A tiny explicit route table for <c>/api</c> (no reflection, no request delegate generator):
/// exact segment templates with <c>{name}</c> placeholders. Unknown path → 404 <c>no_route</c>;
/// known path with another method → 405 <c>method_not_allowed</c> with <c>Allow</c>.
/// Matching is ordinal; route values are taken verbatim (percent-decoded by the server).
/// </summary>
internal sealed class ApiRouter
{
    private readonly List<Route> routes = [];

    public void Map(string method, string template, ApiHandler handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        ArgumentException.ThrowIfNullOrEmpty(template);
        ArgumentNullException.ThrowIfNull(handler);
        routes.Add(new Route(method, Split(template), handler));
    }

    public async Task DispatchAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var segments = Split(ctx.Request.Path.Value ?? string.Empty);
        var method = ctx.Request.Method;
        List<string>? allowed = null;

        foreach (var route in routes)
        {
            var args = Match(route.Segments, segments);
            if (args is null)
            {
                continue;
            }

            if (string.Equals(route.Method, method, StringComparison.Ordinal)
                || (string.Equals(method, HttpMethods.Head, StringComparison.Ordinal)
                    && string.Equals(route.Method, HttpMethods.Get, StringComparison.Ordinal)))
            {
                await route.Handler(ctx, args).ConfigureAwait(false);
                return;
            }

            allowed ??= [];
            if (!allowed.Contains(route.Method, StringComparer.Ordinal))
            {
                allowed.Add(route.Method);
            }
        }

        if (allowed is not null)
        {
            ctx.Response.Headers.Allow = string.Join(", ", allowed);
            throw new ApiException(StatusCodes.Status405MethodNotAllowed, "method_not_allowed",
                $"method {method} is not allowed for {ctx.Request.Path}.");
        }

        throw new ApiException(StatusCodes.Status404NotFound, "no_route", $"no API route for {ctx.Request.Path}.");
    }

    private static string[] Split(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static List<string>? Match(string[] template, string[] path)
    {
        if (template.Length != path.Length)
        {
            return null;
        }

        var args = new List<string>();
        for (var i = 0; i < template.Length; i++)
        {
            var t = template[i];
            if (t.Length > 2 && t[0] == '{' && t[^1] == '}')
            {
                args.Add(path[i]);
            }
            else if (!string.Equals(t, path[i], StringComparison.Ordinal))
            {
                return null;
            }
        }

        return args;
    }

    private sealed record Route(string Method, string[] Segments, ApiHandler Handler);
}
