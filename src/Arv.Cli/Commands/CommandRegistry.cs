using Arv.Cli.Cli;

namespace Arv.Cli.Commands;

/// <summary>
/// The explicit list of CLI commands (contracts/extension-points.md §1).
/// </summary>
/// <remarks>
/// To add a command: create <c>src/Arv.Cli/Commands/&lt;Name&gt;Command.cs</c> implementing
/// <see cref="ICommand"/>, then add exactly one line below — <c>new &lt;Name&gt;Command(),</c> —
/// keeping the list in alphabetical (ordinal) order by command name. Nothing else changes:
/// arguments arrive in <see cref="CommandContext.Args"/>, and the repository and store are
/// available lazily via <see cref="CommandContext.Repo"/> and <see cref="CommandContext.Store"/>.
/// One line per command keeps parallel specs (003, 005, 006) from conflicting here.
/// </remarks>
public static class CommandRegistry
{
    public static IReadOnlyList<ICommand> All { get; } =
    [
        new GateCommand(),
        new InitCommand(),
        new LessonCommand(),
        new McpCommand(),
        new ReplyCommand(),
        new ServeCommand(),
        new ShowCommand(),
        new SubmitCommand(),
        new WaitCommand(),
    ];
}
