using System.Globalization;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Mcp;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests.Mcp;

/// <summary>Shared helpers of the MCP tool tests: calling a tool, the CLI reference, review states.</summary>
internal static class McpTestSupport
{
    /// <summary>Calls a tool and checks the result's shape (one text item, no <c>structuredContent</c>).</summary>
    public static ToolResult CallTool(IMcpClient client, string name, string? argumentsJson = null)
    {
        var paramsJson = "{\"name\":" + Quote(name)
            + (argumentsJson is null ? string.Empty : ",\"arguments\":" + argumentsJson) + "}";
        var response = client.Request("tools/call", paramsJson);
        Assert.IsFalse(response.TryGetProperty("error", out var error), "tools/call failed: " + error);
        var result = response.GetProperty("result");
        Assert.IsFalse(result.TryGetProperty("structuredContent", out _), "structuredContent must not be used (OQ-2).");
        var content = result.GetProperty("content");
        Assert.AreEqual(1, content.GetArrayLength());
        Assert.AreEqual("text", content[0].GetProperty("type").GetString());
        return new ToolResult(content[0].GetProperty("text").GetString()!, result.GetProperty("isError").GetBoolean());
    }

    /// <summary>The JSON-RPC error of a response: code and message.</summary>
    public static (int Code, string Message) RpcError(JsonElement response)
    {
        var error = response.GetProperty("error");
        return (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()!);
    }

    /// <summary>
    /// The CLI reference for a tool result: <see cref="Dispatcher.Run"/> with the same argv, stdout on exit codes
    /// 0/2/3, stderr without its final LF on 1 (contracts/mcp.md "Результат").
    /// </summary>
    public static ToolResult RunCli(string workingDirectory, OutputFormat format, params string[] args)
    {
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        var io = new ConsoleIo(stdout, stderr, workingDirectory, _ => null, stdoutIsRedirected: true);
        string[] argv = ["--format", format == OutputFormat.Json ? "json" : "toon", .. args];
        var code = Dispatcher.Run(argv, [.. CommandRegistry.All, new ReviewsCommand()], io);
        Assert.IsTrue(code is 0 or 1 or 2 or 3, "unexpected exit code " + code.ToString(CultureInfo.InvariantCulture));
        var err = stderr.ToString();
        return code == 1
            ? new ToolResult(err.EndsWith('\n') ? err[..^1] : err, IsError: true)
            : new ToolResult(stdout.ToString(), IsError: false);
    }

    public static OutputFormat ParseFormat(string format) =>
        string.Equals(format, "json", StringComparison.Ordinal) ? OutputFormat.Json : OutputFormat.Toon;

    /// <summary>A <see cref="GateRepo"/> on <c>feature</c> with one new file <c>a.txt</c> (nothing submitted).</summary>
    public static GateRepo FeatureRepo()
    {
        var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "one\ntwo\nthree\n");
        return repo;
    }

    /// <summary>A human thread on <c>a.txt</c> of the latest submitted round.</summary>
    public static ThreadView HumanThread(GateRepo repo, string body, int lineStart = 1, int lineEnd = 1, ThreadType type = ThreadType.Blocking)
    {
        var last = repo.Last ?? throw new InvalidOperationException("nothing submitted yet");
        return repo.Service.CreateThread(
            new NewThread(last.Review, last.Round, "a.txt", Side.New, lineStart, lineEnd, type, body, Author.Human));
    }

    /// <summary>A verdict with an optional note on the latest submitted round.</summary>
    public static void SetVerdict(GateRepo repo, Verdict verdict, string? note = null)
    {
        var last = repo.Last ?? throw new InvalidOperationException("nothing submitted yet");
        repo.Service.SetVerdict(last.Review, last.Round, verdict, note);
    }

    /// <summary>A JSON string literal for <paramref name="value"/>.</summary>
    public static string Quote(string value)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(value);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }
}
