using System.Collections.Concurrent;
using System.Text.Json;
using Arv.Cli.Cli;

namespace Arv.Cli.Mcp;

/// <summary>
/// The MCP server behind <c>arv mcp</c> (contracts/mcp.md): reads JSON-RPC lines from <c>input</c>, writes one
/// response line per request to <c>output</c>, and returns 0 when <c>input</c> ends. Holds no review state
/// between calls: every tool call resolves the repository and store again, like a separate CLI process.
/// </summary>
internal sealed class McpServer
{
    /// <summary>Revision answered when the client asks for one this server does not know.</summary>
    public const string LatestProtocolVersion = "2025-11-25";

    public const string Instructions =
        "arv gates commits, pushes and pull requests on human review. When a change is ready, call submit, then wait "
        + "for the verdict. On changes_requested fix every open thread, answer it with reply (fixed: true when fixed) "
        + "and submit again. After approval commit exactly the approved files with git in the shell. Tool results are "
        + "the arv CLI output; the next field names CLI commands, each matching the tool of the same name.";

    /// <summary>How long the end of stdin waits for cancelled calls to stop (contracts/mcp.md, SC-004).</summary>
    private static readonly TimeSpan ShutdownLimit = TimeSpan.FromSeconds(1);

    private static readonly string[] SupportedProtocolVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    private readonly Stream input;
    private readonly Stream output;
    private readonly Lock writeLock = new();
    private readonly ConcurrentDictionary<Task, byte> calls = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> active = new(StringComparer.Ordinal);

    public McpServer(Stream input, Stream output, OutputFormat format, string workingDirectory, Func<string, string?> getEnvironmentVariable)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        this.input = input;
        this.output = output;
        Format = format == OutputFormat.Json ? OutputFormat.Json : OutputFormat.Toon;
        WorkingDirectory = workingDirectory;
        GetEnvironmentVariable = getEnvironmentVariable;
    }

    /// <summary>Format of tool results: JSON with <c>arv --format json mcp</c>, TOON otherwise (no human format).</summary>
    public OutputFormat Format { get; }

    public string WorkingDirectory { get; }

    public Func<string, string?> GetEnvironmentVariable { get; }

    /// <summary>Serves until the end of <c>input</c>, then returns 0. Fails only when <c>output</c> cannot be written.</summary>
    public int Run()
    {
        var reader = new LineReader(input);
        while (reader.TryReadLine(out var line, out var oversized))
        {
            if (oversized)
            {
                Send(JsonRpc.Error(null, JsonRpc.ParseError, "Parse error"));
                continue;
            }

            if (IsBlank(line.Span))
            {
                continue;
            }

            using var message = JsonRpc.Parse(line);
            Handle(message);
        }

        // End of stdin: cancel every running call and give them up to a second to stop; none of them answers.
        foreach (var cts in active.Values)
        {
            Cancel(cts);
        }

        Task.WaitAll([.. calls.Keys], ShutdownLimit);
        return Dispatcher.ExitOk;
    }

    private void Handle(JsonRpcMessage message)
    {
        switch (message.Kind)
        {
            case JsonRpcKind.ParseError:
                Send(JsonRpc.Error(null, JsonRpc.ParseError, "Parse error"));
                return;
            case JsonRpcKind.Invalid:
                Send(JsonRpc.Error(message.Id, JsonRpc.InvalidRequest, "Invalid Request"));
                return;
            case JsonRpcKind.Notification when string.Equals(message.Method, "notifications/cancelled", StringComparison.Ordinal):
                HandleCancelled(message.Params);
                return;
            case JsonRpcKind.Response:
            case JsonRpcKind.Notification:
                // Client responses and notifications (initialized, cancelled, others) need no answer yet.
                return;
            case JsonRpcKind.Request when string.Equals(message.Method, "tools/call", StringComparison.Ordinal):
                HandleToolCall(message.Id!, message.Params);
                return;
            case JsonRpcKind.Request:
                Send(HandleRequest(message.Id!, message.Method!, message.Params));
                return;
        }
    }

    private byte[] HandleRequest(string id, string method, JsonElement? @params) => method switch
    {
        "initialize" => JsonRpc.Result(id, writer => WriteInitializeResult(writer, @params)),
        "ping" => JsonRpc.Result(id, writer =>
        {
            writer.WriteStartObject();
            writer.WriteEndObject();
        }),
        "tools/list" => JsonRpc.Result(id, WriteToolsList),
        _ => JsonRpc.Error(id, JsonRpc.MethodNotFound, "Method not found: " + method),
    };

    /// <summary>
    /// <c>tools/call</c>: params and the tool name are checked here (-32602); argument checks give an
    /// <c>isError</c> result at once; the command itself runs on the thread pool so the reader keeps serving
    /// <c>ping</c> and other calls meanwhile (R-CONC-1). The argv is built before the request's
    /// <see cref="JsonDocument"/> is disposed.
    /// </summary>
    private void HandleToolCall(string id, JsonElement? @params)
    {
        if (@params is not { ValueKind: JsonValueKind.Object } p)
        {
            Send(JsonRpc.Error(id, JsonRpc.InvalidParams, "Invalid params: params must be an object"));
            return;
        }

        if (!p.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
        {
            Send(JsonRpc.Error(id, JsonRpc.InvalidParams, "Invalid params: name must be a string"));
            return;
        }

        JsonElement? arguments = null;
        if (p.TryGetProperty("arguments", out var argumentsElement))
        {
            if (argumentsElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
            {
                Send(JsonRpc.Error(id, JsonRpc.InvalidParams, "Invalid params: arguments must be an object"));
                return;
            }

            arguments = argumentsElement;
        }

        var name = nameElement.GetString()!;
        var tool = McpTools.Find(name);
        if (tool is null)
        {
            Send(JsonRpc.Error(id, JsonRpc.InvalidParams, "Unknown tool: " + name));
            return;
        }

        var invocation = McpTools.Prepare(tool, arguments, Format);
        if (invocation.Argv is not { } argv)
        {
            Send(ToolResultLine(id, new ToolResult(invocation.Error!, IsError: true)));
            return;
        }

        var cts = new CancellationTokenSource();
        var tracked = active.TryAdd(id, cts);
        var call = Task.Run(() =>
        {
            try
            {
                var result = ToolRunner.Run(argv, WorkingDirectory, GetEnvironmentVariable, ToolRunner.CommandsFor(cts.Token));
                if (!cts.IsCancellationRequested)
                {
                    Send(ToolResultLine(id, result));
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // The client is gone; there is no one left to answer.
            }
            finally
            {
                if (tracked)
                {
                    active.TryRemove(new KeyValuePair<string, CancellationTokenSource>(id, cts));
                }

                lock (cts)
                {
                    cts.Dispose();
                }
            }
        });
        calls.TryAdd(call, 0);
        call.ContinueWith(t => calls.TryRemove(t, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>
    /// <c>notifications/cancelled</c>: cancels the running call with that <c>requestId</c> (string or number, matched
    /// by its JSON text), so it sends no response; unknown or finished ids are ignored.
    /// </summary>
    private void HandleCancelled(JsonElement? @params)
    {
        if (@params is { ValueKind: JsonValueKind.Object } p
            && p.TryGetProperty("requestId", out var requestId)
            && requestId.ValueKind is JsonValueKind.String or JsonValueKind.Number
            && active.TryGetValue(requestId.GetRawText(), out var cts))
        {
            Cancel(cts);
        }
    }

    private static void Cancel(CancellationTokenSource cts)
    {
        // The call's own finally may dispose the source at the same moment.
        lock (cts)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already finished.
            }
        }
    }

    private static byte[] ToolResultLine(string id, ToolResult result) =>
        JsonRpc.Result(id, writer => WriteToolResult(writer, result.Text, result.IsError));

    private static void WriteInitializeResult(Utf8JsonWriter writer, JsonElement? @params)
    {
        writer.WriteStartObject();
        writer.WriteString("protocolVersion", NegotiateVersion(@params));
        writer.WriteStartObject("capabilities");
        writer.WriteStartObject("tools");
        writer.WriteBoolean("listChanged", false);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartObject("serverInfo");
        writer.WriteString("name", "arv");
        writer.WriteString("version", VersionInfo.Current);
        writer.WriteEndObject();
        writer.WriteString("instructions", Instructions);
        writer.WriteEndObject();
    }

    private static string NegotiateVersion(JsonElement? @params)
    {
        if (@params is { ValueKind: JsonValueKind.Object } p
            && p.TryGetProperty("protocolVersion", out var requested)
            && requested.ValueKind == JsonValueKind.String)
        {
            var value = requested.GetString();
            foreach (var supported in SupportedProtocolVersions)
            {
                if (string.Equals(supported, value, StringComparison.Ordinal))
                {
                    return supported;
                }
            }
        }

        return LatestProtocolVersion;
    }

    private static void WriteToolsList(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("tools");
        foreach (var tool in McpTools.All)
        {
            writer.WriteStartObject();
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WriteStartObject("inputSchema");
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");
            foreach (var argument in tool.Arguments)
            {
                writer.WriteStartObject(argument.Name);
                writer.WriteString("type", argument.Type switch
                {
                    ToolArgumentType.Integer => "integer",
                    ToolArgumentType.Boolean => "boolean",
                    _ => "string",
                });
                writer.WriteString("description", argument.Description);
                if (argument.Minimum is { } minimum)
                {
                    writer.WriteNumber("minimum", minimum);
                }

                if (argument.Maximum is { } maximum)
                {
                    writer.WriteNumber("maximum", maximum);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteStartArray("required");
            foreach (var argument in tool.Arguments)
            {
                if (argument.Required)
                {
                    writer.WriteStringValue(argument.Name);
                }
            }

            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteToolResult(Utf8JsonWriter writer, string text, bool isError)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("content");
        writer.WriteStartObject();
        writer.WriteString("type", "text");
        writer.WriteString("text", text);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteBoolean("isError", isError);
        writer.WriteEndObject();
    }

    private void Send(byte[] line)
    {
        // One lock for every write keeps lines whole when tool calls finish concurrently (R-CONC-1).
        lock (writeLock)
        {
            output.Write(line);
            output.Flush();
        }
    }

    private static bool IsBlank(ReadOnlySpan<byte> line)
    {
        foreach (var b in line)
        {
            if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r'))
            {
                return false;
            }
        }

        return true;
    }
}
