using System.Text.Json;
using Arv.Cli.Cli;

namespace Arv.Cli.Mcp;

/// <summary>Type of a tool argument (contracts/mcp.md "Відображення аргументів").</summary>
internal enum ToolArgumentType
{
    String,
    Integer,
    Boolean,
}

/// <summary>One argument of a tool's input schema.</summary>
internal sealed record ToolArgument(
    string Name,
    ToolArgumentType Type,
    bool Required,
    string Description,
    int? Minimum = null,
    int? Maximum = null);

/// <summary>A tool as <c>tools/list</c> describes it.</summary>
internal sealed record ToolDefinition(string Name, string Description, IReadOnlyList<ToolArgument> Arguments)
{
    /// <summary>The argument with this exact (ordinal) name, or <c>null</c>.</summary>
    public ToolArgument? Find(string name)
    {
        foreach (var argument in Arguments)
        {
            if (string.Equals(argument.Name, name, StringComparison.Ordinal))
            {
                return argument;
            }
        }

        return null;
    }
}

/// <summary>
/// A checked tool call: either the CLI <see cref="Argv"/> to run, or the <see cref="Error"/> text of an
/// argument check that failed before anything ran (contracts/mcp.md "Відображення аргументів", rules 1–2).
/// </summary>
internal sealed record ToolInvocation(IReadOnlyList<string>? Argv, string? Error)
{
    public static ToolInvocation Run(IReadOnlyList<string> argv) => new(argv, null);

    public static ToolInvocation Fail(string error) => new(null, error);
}

/// <summary>What a tool call returns: the command's text and whether it failed (contracts/mcp.md "Результат").</summary>
internal sealed record ToolResult(string Text, bool IsError);

/// <summary>
/// The six MCP tools (FR-010, OQ-1 A), in the order of contracts/mcp.md "Інструменти". There are deliberately
/// no tools for verdicts, human threads, closing reviews, init, serve or hook modes (FR-013).
/// </summary>
internal static class McpTools
{
    public static IReadOnlyList<ToolDefinition> All { get; } =
    [
        new(
            "submit",
            "Snapshot the work tree and submit it for human review as a new round of the current branch's review.",
            [
                new("summary", ToolArgumentType.String, true, "Round summary for the reviewer: what changed and why."),
                new("target", ToolArgumentType.String, false, "Target branch; defaults to the review's target or main."),
            ]),
        new(
            "show",
            "Show a review's latest round: verdict, note, summary and open threads. Without review, the current branch's review.",
            [
                new("review", ToolArgumentType.String, false, "Review id such as r_1; defaults to the current branch's review."),
            ]),
        new(
            "wait",
            "Block until the human gives a verdict on the latest round (default 90 s), then return the same as show.",
            [
                new("review", ToolArgumentType.String, false, "Review id such as r_1; defaults to the current branch's review."),
                new("timeout", ToolArgumentType.Integer, false, "Seconds to wait, 0 to 86400 (default 90); 0 checks once.", 0, 86400),
            ]),
        new(
            "reply",
            "Answer a review thread as the agent; fixed: true also marks it resolved.",
            [
                new("thread", ToolArgumentType.String, true, "Thread id such as t3."),
                new("message", ToolArgumentType.String, true, "Reply text."),
                new("fixed", ToolArgumentType.Boolean, false, "Also mark the thread resolved."),
            ]),
        new(
            "gate",
            "Check whether the current work tree matches the approved round, so a commit would pass the gate.",
            []),
        new(
            "reviews",
            "List all reviews in this repository with branch, status, latest round, verdict and open thread count.",
            []),
    ];

    /// <summary>The tool with this exact (ordinal) name, or <c>null</c>.</summary>
    public static ToolDefinition? Find(string name)
    {
        foreach (var tool in All)
        {
            if (string.Equals(tool.Name, name, StringComparison.Ordinal))
            {
                return tool;
            }
        }

        return null;
    }

    /// <summary>
    /// Checks <paramref name="arguments"/> against <paramref name="tool"/> (unknown property, JSON type; <c>null</c>
    /// means not given) and maps them to the CLI argv with the global <c>--format</c>. Strings go as
    /// <c>--option=value</c> or after <c>--</c>, so a value starting with <c>-</c> never becomes an option; a number
    /// goes as its raw JSON text, so the command itself checks range and form; missing required arguments are left
    /// to the command, whose error text the result carries.
    /// </summary>
    public static ToolInvocation Prepare(ToolDefinition tool, JsonElement? arguments, OutputFormat format)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (arguments is { ValueKind: JsonValueKind.Object } given)
        {
            foreach (var property in given.EnumerateObject())
            {
                var argument = tool.Find(property.Name);
                if (argument is null)
                {
                    return ToolInvocation.Fail($"arv: unknown argument '{property.Name}' for '{tool.Name}'.");
                }

                var value = property.Value;
                if (value.ValueKind == JsonValueKind.Null)
                {
                    values.Remove(property.Name);
                    continue;
                }

                if (!HasType(value, argument.Type))
                {
                    return ToolInvocation.Fail($"arv: argument '{argument.Name}' must be {TypeName(argument.Type)}.");
                }

                values[property.Name] = value;
            }
        }

        var argv = new List<string> { "--format", format == OutputFormat.Json ? "json" : "toon" };
        switch (tool.Name)
        {
            case "submit":
                argv.Add("submit");
                AddOption(argv, "--message", values, "summary");
                AddOption(argv, "--target", values, "target");
                break;
            case "show":
                argv.Add("show");
                AddPositional(argv, values, "review");
                break;
            case "wait":
                argv.Add("wait");
                if (values.TryGetValue("timeout", out var timeout))
                {
                    argv.Add("--timeout=" + timeout.GetRawText());
                }

                AddPositional(argv, values, "review");
                break;
            case "reply":
                argv.Add("reply");
                AddOption(argv, "--message", values, "message");
                if (values.TryGetValue("fixed", out var fixedValue) && fixedValue.ValueKind == JsonValueKind.True)
                {
                    argv.Add("--fixed");
                }

                AddPositional(argv, values, "thread");
                break;
            case "gate":
                argv.Add("gate");
                break;
            case "reviews":
                argv.Add("reviews");
                break;
            default:
                throw new InvalidOperationException("No argv mapping for tool '" + tool.Name + "'.");
        }

        return ToolInvocation.Run(argv);
    }

    private static bool HasType(JsonElement value, ToolArgumentType type) => type switch
    {
        ToolArgumentType.String => value.ValueKind == JsonValueKind.String,
        ToolArgumentType.Integer => value.ValueKind == JsonValueKind.Number,
        ToolArgumentType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        _ => false,
    };

    private static string TypeName(ToolArgumentType type) => type switch
    {
        ToolArgumentType.Integer => "an integer",
        ToolArgumentType.Boolean => "a boolean",
        _ => "a string",
    };

    private static void AddOption(List<string> argv, string option, Dictionary<string, JsonElement> values, string name)
    {
        if (values.TryGetValue(name, out var value))
        {
            argv.Add(option + "=" + value.GetString());
        }
    }

    private static void AddPositional(List<string> argv, Dictionary<string, JsonElement> values, string name)
    {
        if (values.TryGetValue(name, out var value))
        {
            argv.Add("--");
            argv.Add(value.GetString()!);
        }
    }
}
