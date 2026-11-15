namespace Arv.Cli.Cli;

/// <summary>A CLI command (contracts/extension-points.md §1). Register it in <c>Commands/CommandRegistry.cs</c>.</summary>
public interface ICommand
{
    /// <summary>Command name as typed by the user, e.g. <c>submit</c>.</summary>
    string Name { get; }

    /// <summary>One-line description for <c>arv --help</c>.</summary>
    string Summary { get; }

    /// <summary>Runs the command and returns its exit code (docs/plan.md §4.3).</summary>
    int Run(CommandContext ctx);
}
