using System.Text.Json;

namespace Arv.Cli.Hooks;

/// <summary>
/// One agent hook call (data-model.md "HookEvent"): the tool name, the working directory the agent
/// reported, the shell texts to analyse (<c>command</c>, then <c>input</c>) and the edited paths
/// (<c>file_path</c>, <c>path</c>, <c>filePath</c>).
/// </summary>
public sealed record HookEvent(string? ToolName, string? Cwd, IReadOnlyList<string> Texts, IReadOnlyList<string> Paths);

/// <summary>
/// Parses the JSON an agent writes to <c>arv gate --hook</c> stdin (FR-006, FR-007, research.md
/// R-HOOK-1…3). Accepts the Claude-like shape (<c>tool_name</c>, <c>tool_input</c> object, <c>cwd</c>;
/// Claude Code, Copilot <c>PreToolUse</c>, VS Code) and the Copilot CLI camelCase shape
/// (<c>toolName</c>, <c>toolArgs</c> as a JSON string or an object, <c>cwd</c>). Unknown fields are
/// ignored. Uses <see cref="JsonDocument"/> only, so it stays reflection-free under Native AOT.
/// </summary>
public static class HookInput
{
    private static readonly string[] TextKeys = ["command", "input"];
    private static readonly string[] PathKeys = ["file_path", "path", "filePath"];

    /// <summary>Parses UTF-8 JSON (with or without a BOM). Invalid JSON or a non-object root → <see cref="FormatException"/>.</summary>
    public static HookEvent Parse(ReadOnlySpan<byte> utf8Json)
    {
        ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
        if (utf8Json.StartsWith(bom))
        {
            utf8Json = utf8Json[bom.Length..];
        }

        using var document = ParseDocument(utf8Json.ToArray(), "the hook input");
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("the hook input is not a JSON object");
        }

        var toolName = GetString(root, "tool_name") ?? GetString(root, "toolName");
        var cwd = GetString(root, "cwd");

        var texts = new List<string>();
        var paths = new List<string>();

        if (root.TryGetProperty("tool_input", out var toolInput) && toolInput.ValueKind == JsonValueKind.Object)
        {
            Collect(toolInput, texts, paths);
        }
        else if (root.TryGetProperty("toolArgs", out var toolArgs))
        {
            if (toolArgs.ValueKind == JsonValueKind.Object)
            {
                Collect(toolArgs, texts, paths);
            }
            else if (toolArgs.ValueKind == JsonValueKind.String)
            {
                var raw = toolArgs.GetString() ?? string.Empty;
                using var argsDocument = ParseDocument(System.Text.Encoding.UTF8.GetBytes(raw), "'toolArgs'");
                if (argsDocument.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException("'toolArgs' is not a JSON object");
                }

                Collect(argsDocument.RootElement, texts, paths);
            }
        }

        return new HookEvent(toolName, cwd, texts, paths);
    }

    private static JsonDocument ParseDocument(byte[] utf8Json, string what)
    {
        try
        {
            return JsonDocument.Parse(utf8Json);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{what} is not valid JSON: {ex.Message}", ex);
        }
    }

    private static void Collect(JsonElement args, List<string> texts, List<string> paths)
    {
        AddStrings(args, TextKeys, texts);
        AddStrings(args, PathKeys, paths);
    }

    private static void AddStrings(JsonElement args, string[] keys, List<string> target)
    {
        foreach (var key in keys)
        {
            var value = GetString(args, key);
            if (!string.IsNullOrEmpty(value))
            {
                target.Add(value);
            }
        }
    }

    private static string? GetString(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
