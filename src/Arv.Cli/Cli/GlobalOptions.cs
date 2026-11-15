using Arv.Core;

namespace Arv.Cli.Cli;

/// <summary>
/// Global options that precede the command name (contracts/cli.md). Everything from the first
/// argument that does not start with <c>-</c> belongs to the command.
/// </summary>
public sealed class GlobalOptions
{
    private GlobalOptions()
    {
    }

    public bool Version { get; private set; }

    public bool Help { get; private set; }

    public bool Debug { get; private set; }

    /// <summary>Explicit <c>--format</c> value, or <c>null</c> when absent.</summary>
    public OutputFormat? Format { get; private set; }

    /// <summary>Command name, or <c>null</c> when only global options were given.</summary>
    public string? CommandName { get; private set; }

    /// <summary>Arguments after the command name.</summary>
    public IReadOnlyList<string> CommandArgs { get; private set; } = [];

    /// <summary>First parse error; deferred so that <c>--version</c> anywhere among globals still wins.</summary>
    public ArvException? Error { get; private set; }

    public static GlobalOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var result = new GlobalOptions();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg.Length < 2 || arg[0] != '-')
            {
                result.CommandName = arg;
                result.CommandArgs = args.Skip(i + 1).ToArray();
                break;
            }

            switch (arg)
            {
                case "--version":
                    // contracts/cli.md: the remaining arguments are ignored.
                    result.Version = true;
                    return result;
                case "--help":
                case "-h":
                    result.Help = true;
                    continue;
                case "--debug":
                    result.Debug = true;
                    continue;
                case "--format":
                    if (i + 1 >= args.Count)
                    {
                        result.Error ??= new ArvException("option '--format' requires a value (toon or json).");
                        continue;
                    }

                    result.SetFormat(args[++i]);
                    continue;
            }

            if (arg.StartsWith("--format=", StringComparison.Ordinal))
            {
                result.SetFormat(arg["--format=".Length..]);
                continue;
            }

            result.Error ??= new ArvException($"unknown option '{arg}'. Run 'arv --help'.");
        }

        return result;
    }

    /// <summary>Resolves the effective format: explicit value, else TOON when stdout is redirected, else human text.</summary>
    public static OutputFormat ResolveFormat(OutputFormat? explicitFormat, bool stdoutIsRedirected) =>
        explicitFormat ?? (stdoutIsRedirected ? OutputFormat.Toon : OutputFormat.Human);

    private void SetFormat(string value)
    {
        switch (value)
        {
            case "toon":
                Format = OutputFormat.Toon;
                break;
            case "json":
                Format = OutputFormat.Json;
                break;
            default:
                Error ??= new ArvException($"invalid --format '{value}' (expected toon or json).");
                break;
        }
    }
}
