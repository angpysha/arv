using Arv.Core;

namespace Arv.Cli.Cli;

/// <summary>
/// Entry point of the CLI: global options → <c>--version</c>/<c>--help</c> → command lookup →
/// <see cref="CommandContext"/> → <see cref="ICommand.Run"/>, with uniform error reporting.
/// </summary>
public static class Dispatcher
{
    public const int ExitOk = 0;
    public const int ExitError = 1;

    public static int Run(string[] args, IReadOnlyList<ICommand> commands, ConsoleIo io)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(io);

        var debug = string.Equals(io.GetEnvironmentVariable("ARV_DEBUG"), "1", StringComparison.Ordinal);
        try
        {
            var options = GlobalOptions.Parse(args);
            debug |= options.Debug;

            if (options.Version)
            {
                io.Out.Write("arv " + VersionInfo.Current + "\n");
                return ExitOk;
            }

            if (options.Error is not null)
            {
                throw options.Error;
            }

            if (options.Help || options.CommandName is null)
            {
                io.Out.Write(HelpPrinter.Render(commands));
                return ExitOk;
            }

            var command = Find(commands, options.CommandName)
                ?? throw new ArvException($"unknown command '{options.CommandName}'. Run 'arv --help'.");

            using var context = new CommandContext(
                options.CommandArgs,
                GlobalOptions.ResolveFormat(options.Format, io.StdoutIsRedirected),
                stdoutIsTerminal: !io.StdoutIsRedirected,
                io.Out,
                io.Err,
                io.WorkingDirectory);
            return command.Run(context);
        }
#pragma warning disable CA1031 // The dispatcher is the last line of defence: every failure becomes "arv: <message>".
        catch (Exception ex)
#pragma warning restore CA1031
        {
            io.Err.Write("arv: " + ex.Message + "\n");
            if (debug)
            {
                io.Err.Write(ex.ToString() + "\n");
            }

            return ExitError;
        }
    }

    private static ICommand? Find(IReadOnlyList<ICommand> commands, string name)
    {
        foreach (var command in commands)
        {
            if (string.Equals(command.Name, name, StringComparison.Ordinal))
            {
                return command;
            }
        }

        return null;
    }
}
