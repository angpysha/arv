using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Arv.Cli.Init;

/// <summary>Canonical contents written by <c>arv init</c> (contracts/hook-files.md).</summary>
public static class HookTemplates
{
    /// <summary>The command every agent hook runs; also identifies arv's entry in <c>.claude/settings.json</c>.</summary>
    public const string HookCommand = "arv gate --hook";

    /// <summary>Claude Code <c>PreToolUse</c> matcher (R-HOOK-1).</summary>
    public const string ClaudeMatcher = "Bash|PowerShell|Monitor|Edit|Write|MultiEdit|NotebookEdit";

    /// <summary>Hook timeout in seconds for both Claude Code and Copilot.</summary>
    public const int TimeoutSeconds = 30;

    /// <summary>Marker line that identifies arv's <c>pre-push</c> hook.</summary>
    public const string PrePushMarker = "# arv:pre-push";

    private const string MissingArvReason = "arv gate: arv is not on PATH. Next: Install arv or ask the human.";

    /// <summary>
    /// The deny JSON (contracts/cli.md R-OUT-1) the Copilot hook prints when <c>arv</c> is not on
    /// <c>PATH</c>. It contains no single quote, so it can sit inside single quotes in sh and PowerShell.
    /// </summary>
    public static string MissingArvDenyJson { get; } =
        "{\"permissionDecision\":\"deny\",\"permissionDecisionReason\":\"" + MissingArvReason
        + "\",\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"deny\","
        + "\"permissionDecisionReason\":\"" + MissingArvReason + "\"}}";

    /// <summary>The <c>bash</c> command of the Copilot hook.</summary>
    public static string CopilotBashCommand { get; } =
        "if ! command -v arv >/dev/null 2>&1; then printf '%s\\n' '" + MissingArvDenyJson
        + "'; echo '" + MissingArvReason + "' >&2; exit 0; fi; " + HookCommand + "; rc=$?; [ $rc -eq 2 ] && exit 0; exit $rc";

    /// <summary>
    /// The <c>powershell</c> command of the Copilot hook. Like the bash one it turns arv's deny (exit 2,
    /// deny JSON on stdout) into exit 0, because Copilot CLI ≥ 1.0.113 shows the agent the JSON reason only
    /// on exit 0 (research R-HOOK-2); any other code passes through (<c>exit $LASTEXITCODE</c>).
    /// </summary>
    public static string CopilotPowerShellCommand { get; } =
        "if (-not (Get-Command arv -ErrorAction SilentlyContinue)) { Write-Output '" + MissingArvDenyJson
        + "'; [Console]::Error.WriteLine('" + MissingArvReason + "'); exit 0 }; " + HookCommand
        + "; if ($LASTEXITCODE -eq 2) { exit 0 }; exit $LASTEXITCODE";

    /// <summary>JSON text of the canonical Claude Code <c>PreToolUse</c> entry (single line).</summary>
    public static string ClaudeEntryJson { get; } =
        "{\"matcher\":\"" + ClaudeMatcher + "\",\"hooks\":[{\"type\":\"command\",\"command\":\""
        + HookCommand + "\",\"timeout\":" + TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}]}";

    /// <summary>Body of the <c>AGENTS.md</c> block (between the marker lines, <c>\n</c> line ends).</summary>
    public static string AgentsBlockBody { get; } =
        "## Code review with arv\n"
        + "\n"
        + "This repository gates commits, pushes and pull requests on human review through `arv`.\n"
        + "\n"
        + "1. When a change is ready, run `arv submit -m \"<summary>\"`.\n"
        + "2. Wait for the verdict with `arv show` (or `arv wait`). Fix every open thread, reply with\n"
        + "   `arv reply <thread> -m \"<text>\"`, and submit again.\n"
        + "3. After approval, commit exactly the approved files without editing anything:\n"
        + "   `git add -A && git commit -m \"<message>\"`, then `git push` and `gh pr create`. If the human asked\n"
        + "   to commit only some of them, stage just those: `git add <files> && git commit -m \"<message>\"`.\n"
        + "4. `arv gate` tells you whether the current state is approved. The agent hooks block any commit,\n"
        + "   push or pull request that does not match the approved state; do not try to work around them and do\n"
        + "   not edit `.claude/settings*.json`, `.github/hooks/` or `.github/copilot/settings*.json`.\n";

    public const string AgentsBeginMarker = "<!-- arv:begin -->";
    public const string AgentsEndMarker = "<!-- arv:end -->";

    /// <summary>Body of the <c>.gitignore</c> block (between the marker lines, <c>\n</c> line ends).</summary>
    public static string GitignoreBlockBody { get; } =
        "/.arv/arv.db\n"
        + "/.arv/arv.db-wal\n"
        + "/.arv/arv.db-shm\n"
        + "/.arv/daemon.json\n";

    public const string GitignoreBeginMarker = "# arv:begin";
    public const string GitignoreEndMarker = "# arv:end";

    /// <summary>The <c>pre-push</c> script; always <c>\n</c> line ends (a <c>\r</c> breaks the shebang).</summary>
    public static string PrePushScript { get; } =
        "#!/bin/sh\n"
        + PrePushMarker + " (installed by arv init --git-hook; remove this file to disable)\n"
        + "exec arv gate --pre-push \"$@\"\n";

    /// <summary>Writer options shared by the JSON files: 2-space indent, non-ASCII kept as is.</summary>
    internal static JsonWriterOptions IndentedOptions(string newline) => new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = true,
        IndentCharacter = ' ',
        IndentSize = 2,
        NewLine = newline,
    };

    /// <summary>The whole <c>.github/hooks/arv.json</c> file, ending with <paramref name="newline"/>.</summary>
    public static string CopilotHooksJson(string newline)
    {
        ArgumentNullException.ThrowIfNull(newline);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, IndentedOptions(newline)))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteStartObject("hooks");
            writer.WriteStartArray("PreToolUse");
            writer.WriteStartObject();
            writer.WriteString("type", "command");
            writer.WriteString("bash", CopilotBashCommand);
            writer.WriteString("powershell", CopilotPowerShellCommand);
            writer.WriteNumber("timeoutSec", TimeoutSeconds);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan) + newline;
    }
}
