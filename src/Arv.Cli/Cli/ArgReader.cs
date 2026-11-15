using Arv.Core;

namespace Arv.Cli.Cli;

/// <summary>Result of <see cref="ArgReader.Parse"/>.</summary>
public sealed class ParsedArgs
{
    private readonly HashSet<string> _flags;
    private readonly Dictionary<string, string> _options;

    internal ParsedArgs(HashSet<string> flags, Dictionary<string, string> options, IReadOnlyList<string> positionals)
    {
        _flags = flags;
        _options = options;
        Positionals = positionals;
    }

    public IReadOnlyList<string> Positionals { get; }

    /// <summary>Whether the flag (e.g. <c>--force</c>) was given.</summary>
    public bool Has(string flag) => _flags.Contains(flag);

    /// <summary>Value of the option (e.g. <c>--title</c>), or <c>null</c> when absent.</summary>
    public string? Get(string option) => _options.TryGetValue(option, out var value) ? value : null;
}

/// <summary>
/// Minimal argument parser for command arguments: flags, options with a value
/// (<c>--name value</c> or <c>--name=value</c>), positionals, and <c>--</c> to end options.
/// Errors are reported as <see cref="ArvException"/>.
/// </summary>
public static class ArgReader
{
    public static ParsedArgs Parse(
        string commandName,
        IReadOnlyList<string> args,
        IReadOnlyCollection<string> flags,
        IReadOnlyCollection<string> options)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(flags);
        ArgumentNullException.ThrowIfNull(options);

        var seenFlags = new HashSet<string>(StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var positionals = new List<string>();
        var optionsEnded = false;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (optionsEnded || arg.Length < 2 || arg[0] != '-')
            {
                positionals.Add(arg);
                continue;
            }

            if (string.Equals(arg, "--", StringComparison.Ordinal))
            {
                optionsEnded = true;
                continue;
            }

            var name = arg;
            string? inlineValue = null;
            var eq = arg.IndexOf('=', StringComparison.Ordinal);
            if (arg.StartsWith("--", StringComparison.Ordinal) && eq > 2)
            {
                name = arg[..eq];
                inlineValue = arg[(eq + 1)..];
            }

            if (Contains(flags, name))
            {
                if (inlineValue is not null)
                {
                    throw new ArvException($"option '{name}' does not take a value.");
                }

                seenFlags.Add(name);
                continue;
            }

            if (Contains(options, name))
            {
                string value;
                if (inlineValue is not null)
                {
                    value = inlineValue;
                }
                else if (i + 1 < args.Count)
                {
                    value = args[++i];
                }
                else
                {
                    throw new ArvException($"option '{name}' requires a value.");
                }

                if (!values.TryAdd(name, value))
                {
                    throw new ArvException($"option '{name}' specified more than once.");
                }

                continue;
            }

            throw new ArvException($"unknown option '{name}' for '{commandName}'. Run 'arv {commandName} --help'.");
        }

        return new ParsedArgs(seenFlags, values, positionals);
    }

    private static bool Contains(IReadOnlyCollection<string> names, string name)
    {
        foreach (var candidate in names)
        {
            if (string.Equals(candidate, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
