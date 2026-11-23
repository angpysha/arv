using Arv.Cli.Output;

namespace Arv.Cli.Hooks;

/// <summary>
/// The deny output of <c>arv gate --hook</c> (FR-008, research.md R-OUT-1, contracts/cli.md
/// "<c>--hook</c>"): stdout is one JSON line (no BOM) carrying both the top-level and the
/// <c>hookSpecificOutput</c> decision, stderr is the same message as plain text. Allow prints nothing.
/// </summary>
public static class HookResponse
{
    public const string Prefix = "arv gate: ";

    /// <summary>Builds <c>arv gate: {reason} Next: {next}</c> as the stdout JSON line and the stderr line, each ending in <c>\n</c>.</summary>
    public static (string Stdout, string Stderr) Deny(string reason, string next)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(next);

        // One line on stderr too: agents show it verbatim, and a git error text may carry newlines.
        var message = $"{Prefix}{reason} Next: {next}".ReplaceLineEndings(" ");
        var stdout = JsonOutput.Render(writer =>
        {
            writer.WriteString("permissionDecision", "deny");
            writer.WriteString("permissionDecisionReason", message);
            writer.WriteStartObject("hookSpecificOutput");
            writer.WriteString("hookEventName", "PreToolUse");
            writer.WriteString("permissionDecision", "deny");
            writer.WriteString("permissionDecisionReason", message);
            writer.WriteEndObject();
        });

        return (stdout, message + "\n");
    }
}
