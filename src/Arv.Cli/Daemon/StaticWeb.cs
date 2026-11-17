using Arv.Cli.Daemon.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Arv.Cli.Daemon;

/// <summary>Embedded web UI with SPA fallback (task T010).</summary>
internal static class StaticWeb
{
    public static void Use(WebApplication app, DaemonOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);
        app.Run(ctx => ApiErrors.WriteAsync(ctx, StatusCodes.Status404NotFound, "web_ui_missing", "the web UI is not embedded in this build."));
    }
}
