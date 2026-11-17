using System.Globalization;
using System.Net;
using Arv.Cli.Daemon.Api;
using Arv.Cli.Daemon.Events;
using Arv.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Arv.Cli.Daemon;

/// <summary>A started daemon: the web application and the port it actually listens on.</summary>
internal sealed class RunningDaemon : IAsyncDisposable
{
    private int stopped;

    public RunningDaemon(WebApplication app, int port)
    {
        App = app;
        Port = port;
    }

    public WebApplication App { get; }

    public int Port { get; }

    /// <summary><c>http://127.0.0.1:&lt;port&gt;/</c>.</summary>
    public string Url => "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture) + "/";

    /// <summary>Completes when the host is shutting down (Ctrl+C, SIGTERM or <see cref="StopAsync"/>).</summary>
    public Task WaitForShutdownAsync(CancellationToken cancellationToken = default) =>
        App.WaitForShutdownAsync(cancellationToken);

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref stopped, 1) == 0)
        {
            await App.StopAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await App.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// Builds and starts the daemon (plan "Summary", research R-HOST-1…R-HOST-4): slim ASP.NET Core
/// host, Kestrel on 127.0.0.1 only, logging to stderr, no configuration sources (a repository's
/// <c>appsettings.json</c> or <c>ASPNETCORE_*</c> variables must not move the listener), then the
/// pipeline: error handler → guards → <c>/api</c> router → static web UI.
/// </summary>
internal static class DaemonHost
{
    public static bool IsApiPath(PathString path) => path.StartsWithSegments("/api", StringComparison.Ordinal);

    /// <summary>
    /// Starts listening. With <see cref="DaemonOptions.Port"/> set, a busy port is an <see cref="ArvException"/>;
    /// without it, a busy <see cref="DaemonOptions.DefaultPort"/> falls back to a system-chosen port (R-HOST-2).
    /// </summary>
    public static async Task<RunningDaemon> StartAsync(DaemonOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Port is int port)
        {
            return await StartOnAsync(options, port, cancellationToken).ConfigureAwait(false)
                ?? throw new ArvException(
                    $"port {port.ToString(CultureInfo.InvariantCulture)} is already in use; choose another with --port or omit it.");
        }

        return await StartOnAsync(options, DaemonOptions.DefaultPort, cancellationToken).ConfigureAwait(false)
            ?? await StartOnAsync(options, 0, cancellationToken).ConfigureAwait(false)
            ?? throw new ArvException("could not listen on any port of 127.0.0.1.");
    }

    /// <summary>Null when the port is in use; the failed application is disposed (a new one is needed per attempt).</summary>
    private static async Task<RunningDaemon?> StartOnAsync(DaemonOptions options, int port, CancellationToken cancellationToken)
    {
        var app = Build(options, port);
        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex) when (ex.InnerException is AddressInUseException)
        {
            await app.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        var address = app.Services.GetRequiredService<IServer>().Features
            .GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
        return new RunningDaemon(app, new Uri(address).Port);
    }

    private static WebApplication Build(DaemonOptions options, int port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
        });

        // Nothing from the current directory or the environment may configure the daemon.
        builder.Configuration.Sources.Clear();

        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Server.Kestrel", LogLevel.Error);

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Listen(IPAddress.Loopback, port);
        });
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(3));

        EventHub.Register(builder.Services, options);

        var app = builder.Build();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("arv");

        app.Use(async (ctx, next) =>
        {
            try
            {
                await next(ctx).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
            {
                // The client went away; nothing to answer.
            }
#pragma warning disable CA1031 // Last line of defence: every failure becomes a JSON error body.
            catch (Exception ex) when (!ctx.Response.HasStarted)
#pragma warning restore CA1031
            {
                var (status, _, _) = ApiErrors.Map(ex);
                if (status >= StatusCodes.Status500InternalServerError)
                {
                    logger.LogError(ex, "{Method} {Path} failed", ctx.Request.Method, ctx.Request.Path);
                }

                await ApiErrors.WriteAsync(ctx, ex).ConfigureAwait(false);
            }
        });

        app.Use(RequestGuards.InvokeAsync);

        var router = new ApiRouter();
        ReviewReadEndpoints.Map(router, options);
        ReviewWriteEndpoints.Map(router, options);
        EventStream.Map(router, options);

        app.Use((ctx, next) => IsApiPath(ctx.Request.Path) ? router.DispatchAsync(ctx) : next(ctx));

        StaticWeb.Use(app, options);
        return app;
    }
}
