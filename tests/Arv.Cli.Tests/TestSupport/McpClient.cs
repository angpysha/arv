using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Mcp;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>
/// A minimal MCP test client over a pair of streams: writes requests and notifications as lines, reads
/// response lines in the background, and matches responses to requests by <c>id</c>.
/// </summary>
internal sealed class McpClient : IMcpClient
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream toServer;
    private readonly Stream fromServer;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> pending = new(StringComparer.Ordinal);
    private readonly BlockingCollection<string> lines = [];
    private readonly ConcurrentQueue<string> allLines = new();
    private readonly Task readLoop;
    private readonly Lock writeLock = new();
    private int nextId;

    public McpClient(Stream toServer, Stream fromServer)
    {
        this.toServer = toServer;
        this.fromServer = fromServer;
        readLoop = Task.Run(ReadLoop);
    }

    /// <summary>Every line the server wrote so far, in order (including responses matched by <see cref="Request"/>).</summary>
    public IReadOnlyList<string> AllLines => [.. allLines];

    /// <summary>Completes when the server's output ends.</summary>
    public Task Completion => readLoop;

    /// <summary>Sends a request with a fresh numeric id and returns the whole response object.</summary>
    public JsonElement Request(string method, string? paramsJson = null, TimeSpan? timeout = null)
    {
        var id = Interlocked.Increment(ref nextId).ToString(CultureInfo.InvariantCulture);
        return RequestWithId(id, method, paramsJson, timeout);
    }

    /// <summary>Sends a request with the given raw JSON id token (e.g. <c>"\"abc\""</c> or <c>0</c>).</summary>
    public JsonElement RequestWithId(string rawId, string method, string? paramsJson = null, TimeSpan? timeout = null)
    {
        var tcs = BeginRequest(rawId, method, paramsJson);
        return Await(tcs, rawId, method, timeout);
    }

    /// <summary>Sends a request and returns a task for its response, for concurrent calls.</summary>
    public Task<JsonElement> RequestAsync(string method, string? paramsJson = null)
    {
        var id = Interlocked.Increment(ref nextId).ToString(CultureInfo.InvariantCulture);
        return BeginRequest(id, method, paramsJson).Task;
    }

    /// <summary>The id the next <see cref="Request"/> or <see cref="RequestAsync"/> will use.</summary>
    public int PeekNextId() => Volatile.Read(ref nextId) + 1;

    public void Notify(string method, string? paramsJson = null)
    {
        var json = "{\"jsonrpc\":\"2.0\",\"method\":" + JsonSerializerQuote(method)
            + (paramsJson is null ? string.Empty : ",\"params\":" + paramsJson) + "}";
        SendRaw(json + "\n");
    }

    /// <summary>Writes the text as is (include the line ending).</summary>
    public void SendRaw(string text) => SendRaw(Utf8NoBom.GetBytes(text));

    public void SendRaw(byte[] bytes)
    {
        lock (writeLock)
        {
            toServer.Write(bytes);
            toServer.Flush();
        }
    }

    /// <summary>The next line the server wrote that no pending request claimed, or throws on timeout.</summary>
    public string NextLine(TimeSpan? timeout = null)
    {
        if (!lines.TryTake(out var line, timeout ?? DefaultTimeout))
        {
            throw new TimeoutException("No line from the MCP server within the timeout.");
        }

        return line;
    }

    /// <summary>Whether the server writes an unclaimed line within <paramref name="within"/>.</summary>
    public bool TryNextLine(TimeSpan within, out string? line) => lines.TryTake(out line, within);

    /// <summary>Closes the stream to the server (its stdin).</summary>
    public void CloseInput() => toServer.Dispose();

    public void Dispose()
    {
        toServer.Dispose();
        fromServer.Dispose();
        lines.Dispose();
    }

    private TaskCompletionSource<JsonElement> BeginRequest(string rawId, string method, string? paramsJson)
    {
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!pending.TryAdd(rawId, tcs))
        {
            throw new InvalidOperationException($"Request id {rawId} is already pending.");
        }

        var json = "{\"jsonrpc\":\"2.0\",\"id\":" + rawId + ",\"method\":" + JsonSerializerQuote(method)
            + (paramsJson is null ? string.Empty : ",\"params\":" + paramsJson) + "}";
        SendRaw(json + "\n");
        return tcs;
    }

    private JsonElement Await(TaskCompletionSource<JsonElement> tcs, string rawId, string method, TimeSpan? timeout)
    {
        if (!tcs.Task.Wait(timeout ?? DefaultTimeout))
        {
            pending.TryRemove(rawId, out _);
            throw new TimeoutException($"No response to '{method}' (id {rawId}) within the timeout.");
        }

        return tcs.Task.Result;
    }

    private void ReadLoop()
    {
        using var reader = new StreamReader(fromServer, Utf8NoBom, detectEncodingFromByteOrderMarks: false);
        try
        {
            while (reader.ReadLine() is { } line)
            {
                allLines.Enqueue(line);
                if (TryClaim(line))
                {
                    continue;
                }

                lines.Add(line);
            }
        }
        catch (IOException)
        {
            // The server side went away.
        }
        catch (ObjectDisposedException)
        {
            // Disposed by the test.
        }
        finally
        {
            lines.CompleteAdding();
            foreach (var (_, tcs) in pending)
            {
                tcs.TrySetException(new EndOfStreamException("The MCP server closed its output."));
            }
        }
    }

    private bool TryClaim(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("method", out _)
                || !root.TryGetProperty("id", out var id)
                || id.ValueKind == JsonValueKind.Null)
            {
                return false;
            }

            if (pending.TryRemove(id.GetRawText(), out var tcs))
            {
                tcs.TrySetResult(root.Clone());
                return true;
            }
        }
        catch (JsonException)
        {
            // Not JSON: left for the test to inspect.
        }

        return false;
    }

    private static string JsonSerializerQuote(string value)
    {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(value);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}

/// <summary>An <see cref="McpServer"/> running in this process over in-memory pipes, with a client attached.</summary>
internal sealed class InProcessMcp : IMcpHost
{
    private InProcessMcp(IMcpClient client, Task<int> server)
    {
        Client = client;
        Server = server;
    }

    public IMcpClient Client { get; }

    /// <summary>The server's <see cref="McpServer.Run"/>; completes with its exit code.</summary>
    public Task<int> Server { get; }

    public static InProcessMcp Start(string workingDirectory, OutputFormat format = OutputFormat.Toon, Func<string, string?>? getEnv = null)
    {
        var toServer = new Pipe();
        var fromServer = new Pipe();
        var serverInput = toServer.Reader.AsStream();
        var serverOutput = fromServer.Writer.AsStream();
        var server = Task.Run(() =>
        {
            try
            {
                return new McpServer(serverInput, serverOutput, format, workingDirectory, getEnv ?? (_ => null)).Run();
            }
            finally
            {
                serverOutput.Dispose();
                serverInput.Dispose();
            }
        });
        var client = new McpClient(toServer.Writer.AsStream(), fromServer.Reader.AsStream());
        return new InProcessMcp(client, server);
    }

    /// <inheritdoc/>
    public int Stop(TimeSpan timeout)
    {
        Client.CloseInput();
        if (!Server.Wait(timeout))
        {
            throw new TimeoutException($"The MCP server did not return within {timeout} after its input closed.");
        }

        return Server.Result;
    }

    public void Dispose()
    {
        Client.CloseInput();
        Server.Wait(McpClient.DefaultTimeout);
        Client.Dispose();
    }
}
