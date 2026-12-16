using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Arv.Cli.Mcp;

/// <summary>What one input line turned out to be (contracts/mcp.md "Транспорт").</summary>
internal enum JsonRpcKind
{
    /// <summary>An object with <c>method</c> and an <c>id</c> property (string or number).</summary>
    Request,

    /// <summary>An object with <c>method</c> and no <c>id</c> property.</summary>
    Notification,

    /// <summary>A response from the client (<c>result</c> or <c>error</c>, no <c>method</c>); ignored.</summary>
    Response,

    /// <summary>Valid JSON that is not a valid message: answered with <c>-32600</c>.</summary>
    Invalid,

    /// <summary>Not JSON, or longer than <see cref="JsonRpc.MaxLineBytes"/>: answered with <c>-32700</c>.</summary>
    ParseError,
}

/// <summary>One parsed input line. Owns the <see cref="JsonDocument"/> behind <see cref="Params"/>.</summary>
internal sealed class JsonRpcMessage : IDisposable
{
    private readonly JsonDocument? document;

    internal JsonRpcMessage(JsonRpcKind kind, string? id, string? method, JsonElement? @params, JsonDocument? document)
    {
        Kind = kind;
        Id = id;
        Method = method;
        Params = @params;
        this.document = document;
    }

    public JsonRpcKind Kind { get; }

    /// <summary>The request id as its raw JSON token (<c>"abc"</c>, <c>0</c>), echoed back unchanged; <c>null</c> otherwise.</summary>
    public string? Id { get; }

    public string? Method { get; }

    /// <summary><c>params</c>, when present.</summary>
    public JsonElement? Params { get; }

    public void Dispose() => document?.Dispose();
}

/// <summary>JSON-RPC 2.0 framing for MCP over stdio: one message per line, written with <see cref="Utf8JsonWriter"/>.</summary>
internal static class JsonRpc
{
    /// <summary>Longest accepted input line, without its line ending (contracts/mcp.md: 4 MiB).</summary>
    public const int MaxLineBytes = 4 * 1024 * 1024;

    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        // Non-ASCII text stays readable on the wire, as in JsonOutput (002).
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 64 };

    /// <summary>Classifies one input line (UTF-8, without its line ending).</summary>
    public static JsonRpcMessage Parse(ReadOnlyMemory<byte> line)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line, DocumentOptions);
        }
        catch (JsonException)
        {
            return new JsonRpcMessage(JsonRpcKind.ParseError, null, null, null, null);
        }

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            // Arrays are batches, which MCP removed in 2025-06-18; scalars are not messages at all.
            return Invalid(document);
        }

        string? method = null;
        if (root.TryGetProperty("method", out var methodElement))
        {
            if (methodElement.ValueKind != JsonValueKind.String)
            {
                return Invalid(document);
            }

            method = methodElement.GetString();
        }

        string? id = null;
        var hasId = root.TryGetProperty("id", out var idElement);
        if (hasId)
        {
            if (idElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            {
                return Invalid(document);
            }

            id = idElement.GetRawText();
        }

        if (method is null)
        {
            var isResponse = root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _);
            return isResponse
                ? new JsonRpcMessage(JsonRpcKind.Response, id, null, null, document)
                : Invalid(document, id);
        }

        JsonElement? @params = root.TryGetProperty("params", out var paramsElement) ? paramsElement : null;
        return new JsonRpcMessage(hasId ? JsonRpcKind.Request : JsonRpcKind.Notification, id, method, @params, document);
    }

    /// <summary>A success response line (UTF-8, ending in <c>\n</c>).</summary>
    public static byte[] Result(string id, Action<Utf8JsonWriter> writeResult)
    {
        ArgumentNullException.ThrowIfNull(writeResult);
        return Write(writer =>
        {
            writer.WriteString("jsonrpc", "2.0");
            WriteId(writer, id);
            writer.WritePropertyName("result");
            writeResult(writer);
        });
    }

    /// <summary>An error response line (UTF-8, ending in <c>\n</c>); <paramref name="id"/> <c>null</c> writes <c>"id":null</c>.</summary>
    public static byte[] Error(string? id, int code, string message) => Write(writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        WriteId(writer, id);
        writer.WriteStartObject("error");
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        writer.WriteEndObject();
    });

    private static JsonRpcMessage Invalid(JsonDocument document, string? id = null) =>
        new(JsonRpcKind.Invalid, id, null, null, document);

    private static void WriteId(Utf8JsonWriter writer, string? id)
    {
        writer.WritePropertyName("id");
        if (id is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteRawValue(id, skipInputValidation: true);
        }
    }

    private static byte[] Write(Action<Utf8JsonWriter> writeBody)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writeBody(writer);
            writer.WriteEndObject();
        }

        var line = new byte[buffer.WrittenCount + 1];
        buffer.WrittenSpan.CopyTo(line);
        line[^1] = (byte)'\n';
        return line;
    }
}
