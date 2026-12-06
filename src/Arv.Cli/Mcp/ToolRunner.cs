using System.Globalization;
using Arv.Cli.Cli;
using Arv.Cli.Commands;

namespace Arv.Cli.Mcp;

/// <summary>
/// Runs a tool's argv through the same <see cref="Dispatcher"/> as the CLI, with stdout and stderr in memory
/// (contracts/mcp.md "Результат"): exit codes 0, 2 and 3 give stdout as is; 1 gives stderr without its final
/// LF and <c>isError</c>. Every call builds its own <see cref="CommandContext"/>, like a separate CLI process.
/// </summary>
internal static class ToolRunner
{
    /// <summary>The CLI commands plus <see cref="ReviewsCommand"/>, which only MCP reaches.</summary>
    public static IReadOnlyList<ICommand> Commands { get; } = [.. CommandRegistry.All, new ReviewsCommand()];

    /// <summary>
    /// <see cref="Commands"/> for one call: <c>wait</c> is replaced by a <see cref="WaitCommand"/> bound to
    /// <paramref name="cancellation"/>, so cancelling the call ends its wait (contracts/mcp.md "Скасування").
    /// </summary>
    public static IReadOnlyList<ICommand> CommandsFor(CancellationToken cancellation)
    {
        var commands = new List<ICommand>(Commands.Count);
        foreach (var command in Commands)
        {
            commands.Add(command is WaitCommand ? new WaitCommand(cancellation) : command);
        }

        return commands;
    }

    public static ToolResult Run(
        IReadOnlyList<string> argv,
        string workingDirectory,
        Func<string, string?> getEnvironmentVariable,
        IReadOnlyList<ICommand>? commands = null)
    {
        ArgumentNullException.ThrowIfNull(argv);
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        var io = new ConsoleIo(stdout, stderr, workingDirectory, getEnvironmentVariable, stdoutIsRedirected: true);
        var code = Dispatcher.Run([.. argv], commands ?? Commands, io);
        if (code == Dispatcher.ExitError)
        {
            var text = stderr.ToString();
            return new ToolResult(text.EndsWith('\n') ? text[..^1] : text, IsError: true);
        }

        return new ToolResult(stdout.ToString(), IsError: false);
    }
}
