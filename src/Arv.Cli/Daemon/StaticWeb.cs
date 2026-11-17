using Arv.Cli.Daemon.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace Arv.Cli.Daemon;

/// <summary>
/// The web UI outside <c>/api</c> (task T010, FR-032/FR-033, contracts/rest-api.md "Статика"):
/// existing files of <see cref="DaemonOptions.WebFiles"/> with content types by extension, a SPA
/// fallback to <c>index.html</c> for any other GET/HEAD, 405 for other methods, and 404
/// <c>web_ui_missing</c> when the build has no web UI. <c>index.html</c> is always <c>no-cache</c>.
/// Runs after the <c>/api</c> router, so <c>/api/*</c> never reaches it.
/// </summary>
internal static class StaticWeb
{
    private const string IndexFile = "index.html";
    private const string HtmlContentType = "text/html; charset=utf-8";
    private const string NoCache = "no-cache";

    public static void Use(WebApplication app, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);

        var files = options.WebFiles;
        var index = files.GetFileInfo(IndexFile);
        if (!index.Exists || index.IsDirectory)
        {
            app.Run(ctx => ApiErrors.WriteAsync(ctx, StatusCodes.Status404NotFound, "web_ui_missing",
                "the web UI is not embedded in this build; the REST API under /api still works."));
            return;
        }

        // No UseDirectoryBrowser / UseDefaultFiles: a directory falls through to the SPA fallback.
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            ServeUnknownFileTypes = true,
            DefaultContentType = "application/octet-stream",
            OnPrepareResponse = file =>
            {
                if (IsIndex(file.File))
                {
                    file.Context.Response.ContentType = HtmlContentType;
                    file.Context.Response.Headers.CacheControl = NoCache;
                }
            },
        });

        app.Run(ctx => FallbackAsync(ctx, files));
    }

    private static bool IsIndex(IFileInfo file) =>
        string.Equals(file.Name, IndexFile, StringComparison.Ordinal);

    private static async Task FallbackAsync(HttpContext ctx, IFileProvider files)
    {
        var method = ctx.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            ctx.Response.Headers.Allow = "GET, HEAD";
            await ApiErrors.WriteAsync(ctx, StatusCodes.Status405MethodNotAllowed, "method_not_allowed",
                $"method {method} is not allowed outside /api; use GET or HEAD.").ConfigureAwait(false);
            return;
        }

        // Re-read per request: a test provider may change, and IFileInfo is cheap.
        var index = files.GetFileInfo(IndexFile);
        if (!index.Exists || index.IsDirectory)
        {
            await ApiErrors.WriteAsync(ctx, StatusCodes.Status404NotFound, "web_ui_missing",
                "the web UI is not embedded in this build; the REST API under /api still works.").ConfigureAwait(false);
            return;
        }

        var response = ctx.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = HtmlContentType;
        response.Headers.CacheControl = NoCache;
        if (index.Length >= 0)
        {
            response.ContentLength = index.Length;
        }

        if (HttpMethods.IsHead(method))
        {
            return;
        }

        await response.SendFileAsync(index, ctx.RequestAborted).ConfigureAwait(false);
    }
}
