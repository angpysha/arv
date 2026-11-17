using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arv.Cli.Output;
using Arv.Core;

namespace Arv.Cli.Init;

/// <summary>
/// Merges arv's <c>PreToolUse</c> entry into <c>.claude/settings.json</c> (FR-027, R-INIT-1,
/// contracts/hook-files.md). Other keys and hooks are kept in order; an existing arv entry is replaced
/// in place, otherwise the entry is appended. Comments and trailing commas are accepted when reading
/// (comments are not preserved when the file has to be rewritten).
/// </summary>
public static class ClaudeSettingsFile
{
    public const string RelativePath = ".claude/settings.json";

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static InstallResult Install(string workTreeRoot)
    {
        ArgumentNullException.ThrowIfNull(workTreeRoot);
        var fullPath = InstallFiles.FullPath(workTreeRoot, RelativePath);
        var display = InstallFiles.DisplayPath(workTreeRoot, fullPath);
        var existing = InstallFiles.Read(fullPath, display);

        var root = existing is null || string.IsNullOrWhiteSpace(existing.Text)
            ? new JsonObject()
            : Parse(existing.Text, display);

        if (root is not JsonObject rootObject)
        {
            throw new ArvException($"cannot update '{display}': the top-level value is not an object.");
        }

        var hooks = GetOrAdd(rootObject, "hooks", static () => new JsonObject(), "an object", display);
        var preToolUse = GetOrAdd(hooks, "PreToolUse", static () => new JsonArray(), "an array", display);

        var canonical = JsonNode.Parse(HookTemplates.ClaudeEntryJson)!;
        var index = FindArvEntry(preToolUse);
        if (index >= 0)
        {
            if (existing is not null && JsonNode.DeepEquals(preToolUse[index], canonical))
            {
                // Already canonical: leave the user's formatting (and comments) alone.
                return new InstallResult(display, InstallAction.Unchanged);
            }

            preToolUse[index] = canonical;
        }
        else
        {
            preToolUse.Add(canonical);
        }

        var newline = existing?.Newline ?? "\n";
        var text = Serialize(rootObject, newline);
        return InstallFiles.WriteIfChanged(fullPath, display, existing, InstallFiles.Encode(text, existing?.HasBom ?? false));
    }

    /// <summary>Index of the first element whose <c>hooks[]</c> has a command starting with <c>arv gate --hook</c>, or -1.</summary>
    internal static int FindArvEntry(JsonArray preToolUse)
    {
        for (var i = 0; i < preToolUse.Count; i++)
        {
            if (preToolUse[i] is JsonObject entry && entry["hooks"] is JsonArray entryHooks)
            {
                foreach (var hook in entryHooks)
                {
                    if (hook is JsonObject hookObject
                        && hookObject["command"] is JsonValue command
                        && command.GetValueKind() == JsonValueKind.String
                        && command.GetValue<string>().Trim().StartsWith(HookTemplates.HookCommand, StringComparison.Ordinal))
                    {
                        return i;
                    }
                }
            }
        }

        return -1;
    }

    private static JsonNode? Parse(string text, string display)
    {
        try
        {
            return JsonNode.Parse(text, nodeOptions: null, DocumentOptions);
        }
        catch (JsonException e)
        {
            throw new ArvException(
                $"cannot update '{display}': invalid JSON ({InstallFiles.TrimPeriod(e.Message)}); fix it and run arv init again.", e);
        }
    }

    private static T GetOrAdd<T>(JsonObject parent, string key, Func<T> create, string kind, string display)
        where T : JsonNode
    {
        if (!parent.TryGetPropertyValue(key, out var node))
        {
            var created = create();
            parent[key] = created;
            return created;
        }

        return node as T ?? throw new ArvException($"cannot update '{display}': '{key}' is not {kind}.");
    }

    private static string Serialize(JsonObject root, string newline)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, HookTemplates.IndentedOptions(newline)))
        {
            root.WriteTo(writer);
        }

        return JsonOutput.UnescapeSurrogatePairs(Encoding.UTF8.GetString(buffer.WrittenSpan)) + newline;
    }
}
