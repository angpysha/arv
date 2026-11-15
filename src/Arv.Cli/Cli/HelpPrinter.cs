using System.Text;

namespace Arv.Cli.Cli;

/// <summary>Renders <c>arv --help</c> (contracts/cli.md).</summary>
public static class HelpPrinter
{
    private const int ColumnGap = 4;

    public static string Render(IReadOnlyList<ICommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var sb = new StringBuilder();
        sb.Append("arv — local review between a coding agent and a human\n");
        sb.Append('\n');
        sb.Append("Usage: arv [--format toon|json] [--debug] <command> [args]\n");
        sb.Append('\n');
        sb.Append("Commands:\n");
        if (commands.Count == 0)
        {
            sb.Append("  (none yet)\n");
        }
        else
        {
            var width = commands.Max(c => c.Name.Length) + ColumnGap;
            foreach (var command in commands.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                sb.Append("  ").Append(command.Name.PadRight(width)).Append(command.Summary).Append('\n');
            }
        }

        sb.Append('\n');
        sb.Append("Run 'arv <command> --help' for command options.\n");
        return sb.ToString();
    }
}
