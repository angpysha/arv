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
internal sealed record ToolDefinition(string Name, string Description, IReadOnlyList<ToolArgument> Arguments);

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
}
