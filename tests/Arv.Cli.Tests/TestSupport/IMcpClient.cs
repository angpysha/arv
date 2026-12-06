using System.Text.Json;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>
/// The test side of an MCP connection: sends requests and notifications as lines and reads the server's lines.
/// Tests depend on this rather than on <see cref="McpClient"/>, so they read the same against any transport.
/// </summary>
internal interface IMcpClient : IDisposable
{
    /// <summary>Every line the server wrote so far, in order (including responses matched by <see cref="Request"/>).</summary>
    IReadOnlyList<string> AllLines { get; }

    /// <summary>Completes when the server's output ends.</summary>
    Task Completion { get; }

    /// <summary>Sends a request with a fresh numeric id and returns the whole response object.</summary>
    JsonElement Request(string method, string? paramsJson = null, TimeSpan? timeout = null);

    /// <summary>Sends a request with the given raw JSON id token (e.g. <c>"\"abc\""</c> or <c>0</c>).</summary>
    JsonElement RequestWithId(string rawId, string method, string? paramsJson = null, TimeSpan? timeout = null);

    /// <summary>Sends a request and returns a task for its response, for concurrent calls.</summary>
    Task<JsonElement> RequestAsync(string method, string? paramsJson = null);

    /// <summary>The id the next <see cref="Request"/> or <see cref="RequestAsync"/> will use.</summary>
    int PeekNextId();

    /// <summary>Sends a notification (no id, no response expected).</summary>
    void Notify(string method, string? paramsJson = null);

    /// <summary>Writes the text as is (include the line ending).</summary>
    void SendRaw(string text);

    /// <summary>Writes the bytes as is.</summary>
    void SendRaw(byte[] bytes);

    /// <summary>The next line the server wrote that no pending request claimed, or throws on timeout.</summary>
    string NextLine(TimeSpan? timeout = null);

    /// <summary>Whether the server writes an unclaimed line within <paramref name="within"/>.</summary>
    bool TryNextLine(TimeSpan within, out string? line);

    /// <summary>Closes the stream to the server (its stdin).</summary>
    void CloseInput();
}

/// <summary>
/// A running <c>arv mcp</c> server with a client attached: in this process (<see cref="InProcessMcp"/>) or as
/// the apphost (<see cref="McpProcess"/>).
/// </summary>
internal interface IMcpHost : IDisposable
{
    IMcpClient Client { get; }

    /// <summary>Closes the server's input and returns its exit code, failing if it takes longer than <paramref name="timeout"/>.</summary>
    int Stop(TimeSpan timeout);
}
