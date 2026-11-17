using System.Globalization;
using Arv.Cli.Cli;
using Arv.Cli.Daemon;
using Arv.Cli.Daemon.Api;
using Arv.Cli.Output;
using Arv.Core;
using Arv.Core.Storage;

namespace Arv.Cli.Commands;

/// <summary>
/// <c>arv serve [--port &lt;N&gt;] [--open]</c> (specs/003-daemon-api/contracts/serve-cli.md): runs the
/// review daemon of this work tree on 127.0.0.1 until Ctrl+C / SIGTERM. Start-up failures are
/// <see cref="ArvException"/>s (exit 1); a normal stop is exit 0 and removes <c>.arv/daemon.json</c>.
/// </summary>
public sealed class ServeCommand : ICommand
{
    private const string Usage =
        "Usage: arv serve [--port <N>] [--open]\n"
        + "\n"
        + "Runs the review UI and API for this work tree on 127.0.0.1 until Ctrl+C.\n"
        + "\n"
        + "Options:\n"
        + "  --port <N>    port to listen on (1-65535); default 7878, or a free port if it is busy\n"
        + "  --open        open the UI in the system browser\n";

    private static readonly string[] Flags = ["--help", "-h", "--open"];
    private static readonly string[] Options = ["--port"];

    public string Name => "serve";

    public string Summary => "Run the review UI and API for this work tree";

    public int Run(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        // Everything is validated before ctx.Repo / ctx.Store, which create .arv/ on first access.
        var args = ArgReader.Parse(Name, ctx.Args, Flags, Options);
        if (args.Has("--help") || args.Has("-h"))
        {
            ctx.Out.Write(Usage);
            return Dispatcher.ExitOk;
        }

        if (args.Positionals.Count > 0)
        {
            throw new ArvException($"unexpected argument '{args.Positionals[0]}' for '{Name}'. Run 'arv {Name} --help'.");
        }

        int? port = args.Get("--port") is { } text ? ParsePort(text) : null;
        return RunAsync(ctx, port, args.Has("--open")).GetAwaiter().GetResult();
    }

    internal static int ParsePort(string text)
    {
        if (text.Length is > 0 and <= 5
            && text[0] is >= '1' and <= '9'
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port <= 65535)
        {
            return port;
        }

        throw new ArvException("option '--port' expects an integer between 1 and 65535.");
    }

    private static async Task<int> RunAsync(CommandContext ctx, int? port, bool open)
    {
        var repo = ctx.Repo;
        var store = ctx.Store;
        var arvDirectory = Path.Combine(repo.Root, ArvStore.DirectoryName);

        if (!DaemonLock.TryAcquire(arvDirectory, out var daemonLock))
        {
            var running = DaemonFile.TryRead(arvDirectory);
            throw new ArvException(running is null
                ? "a daemon is already running for this work tree."
                : $"a daemon is already running for this work tree at {running.Url} (pid {running.Pid.ToString(CultureInfo.InvariantCulture)}).");
        }

        using (daemonLock)
        {
            var options = new DaemonOptions { Repo = repo, Store = store, Git = ctx.Git, Port = port };
            await using var daemon = await DaemonHost.StartAsync(options).ConfigureAwait(false);

            var pid = Environment.ProcessId;
            try
            {
                try
                {
                    DaemonFile.Write(
                        arvDirectory,
                        new DaemonInfoDto(pid, daemon.Port, daemon.Url, repo.Root, UtcTimestamp.Now(), VersionInfo.Current));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new ArvException($"cannot write '{DaemonFile.PathIn(arvDirectory)}': {e.Message.TrimEnd('.')}.", e);
                }

                ctx.Out.Write(StartRecord(ctx.Format, daemon, pid, repo.Root));
                ctx.Out.Flush();

                if (open)
                {
                    BrowserLauncher.TryOpen(daemon.Url, ctx.Err);
                }

                await daemon.WaitForShutdownAsync().ConfigureAwait(false);
            }
            finally
            {
                DaemonFile.DeleteIfOwned(arvDirectory, pid);
            }
        }

        return Dispatcher.ExitOk;
    }

    private static string StartRecord(OutputFormat format, RunningDaemon daemon, int pid, string root) => format switch
    {
        OutputFormat.Json => JsonOutput.Render(w =>
        {
            w.WriteString("url", daemon.Url);
            w.WriteNumber("port", daemon.Port);
            w.WriteNumber("pid", pid);
        }),
        OutputFormat.Toon => new ToonWriter()
            .Field("url", daemon.Url)
            .Field("port", daemon.Port)
            .Field("pid", pid)
            .ToString(),
        _ => $"arv serving {root} at {daemon.Url} (Ctrl+C to stop)\n",
    };
}
