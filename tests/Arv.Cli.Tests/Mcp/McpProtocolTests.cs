using System.Text;
using System.Text.Json;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Mcp;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests.Mcp;

/// <summary>Transport and protocol of <c>arv mcp</c> (contracts/mcp.md "Транспорт", T006), in process over pipes.</summary>
[TestClass]
public sealed class McpProtocolTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    private static JsonElement Result(JsonElement response)
    {
        Assert.IsFalse(response.TryGetProperty("error", out var error), "unexpected error: " + error);
        Assert.AreEqual("2.0", response.GetProperty("jsonrpc").GetString());
        return response.GetProperty("result");
    }

    private static (int Code, string Message) Error(JsonElement response)
    {
        Assert.IsFalse(response.TryGetProperty("result", out _), "expected an error: " + response);
        var error = response.GetProperty("error");
        return (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()!);
    }

    private static JsonElement ParseLine(string line)
    {
        using var doc = JsonDocument.Parse(line);
        return doc.RootElement.Clone();
    }

    [TestMethod]
    [DataRow("2025-11-25")]
    [DataRow("2025-06-18")]
    [DataRow("2025-03-26")]
    [DataRow("2024-11-05")]
    public void Initialize_EchoesSupportedVersion(string version)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var result = Result(mcp.Client.Request("initialize", "{\"protocolVersion\":\"" + version + "\",\"capabilities\":{},\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}"));

        Assert.AreEqual(version, result.GetProperty("protocolVersion").GetString());
        Assert.IsFalse(result.GetProperty("capabilities").GetProperty("tools").GetProperty("listChanged").GetBoolean());
        Assert.AreEqual("arv", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.AreEqual(VersionInfo.Current, result.GetProperty("serverInfo").GetProperty("version").GetString());
        Assert.AreEqual(McpServer.Instructions, result.GetProperty("instructions").GetString());
    }

    [TestMethod]
    [DataRow("{\"protocolVersion\":\"2026-07-28\"}")]
    [DataRow("{\"protocolVersion\":\"1999-01-01\"}")]
    [DataRow("{\"protocolVersion\":5}")]
    [DataRow("{}")]
    [DataRow(null)]
    public void Initialize_UnknownOrMissingVersion_AnswersLatest(string? paramsJson)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var result = Result(mcp.Client.Request("initialize", paramsJson));

        Assert.AreEqual("2025-11-25", result.GetProperty("protocolVersion").GetString());
    }

    [TestMethod]
    public void Initialize_Repeated_AnswersEachTime()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        Result(mcp.Client.Request("initialize", "{\"protocolVersion\":\"2025-06-18\"}"));
        var second = Result(mcp.Client.Request("initialize", "{\"protocolVersion\":\"2024-11-05\"}"));

        Assert.AreEqual("2024-11-05", second.GetProperty("protocolVersion").GetString());
    }

    [TestMethod]
    public void Ping_ReturnsEmptyObject()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var result = Result(mcp.Client.Request("ping"));

        Assert.AreEqual(JsonValueKind.Object, result.ValueKind);
        Assert.AreEqual("{}", result.GetRawText());
    }

    [TestMethod]
    [DataRow("\"server-discover-probe-1\"")]
    [DataRow("0")]
    [DataRow("-7")]
    [DataRow("42")]
    [DataRow("\"\"")]
    [DataRow("\"з пробілом і юнікодом\"")]
    public void Id_IsEchoedUnchanged(string rawId)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var response = mcp.Client.RequestWithId(rawId, "ping");

        Assert.AreEqual(ParseLine(rawId).GetRawText(), response.GetProperty("id").GetRawText());
    }

    [TestMethod]
    [DataRow("server/discover")]
    [DataRow("resources/list")]
    [DataRow("prompts/list")]
    [DataRow("tools/set_verdict")]
    public void UnknownMethod_IsMethodNotFound(string method)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var (code, message) = Error(mcp.Client.Request(method));

        Assert.AreEqual(-32601, code);
        Assert.AreEqual("Method not found: " + method, message);
    }

    [TestMethod]
    public void ClaudeHandshake_DiscoverThenInitialize_BothAnswered()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        // Claude Code and Copilot CLI send both at once, without waiting (research R-CLIENT-1).
        var discover = mcp.Client.RequestAsync("server/discover");
        var initialize = mcp.Client.RequestAsync("initialize", "{\"protocolVersion\":\"2025-11-25\"}");

        Assert.AreEqual(-32601, Error(discover.Result).Code);
        Assert.AreEqual("2025-11-25", Result(initialize.Result).GetProperty("protocolVersion").GetString());
    }

    [TestMethod]
    [DataRow("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":99}}")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/whatever\",\"params\":[1]}")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":{}}")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":6,\"error\":{\"code\":1,\"message\":\"x\"}}")]
    [DataRow("")]
    [DataRow("   ")]
    public void NotificationsClientResponsesAndBlankLines_GetNoAnswer(string line)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        mcp.Client.SendRaw(line + "\n");
        Result(mcp.Client.Request("ping"));

        Assert.IsFalse(mcp.Client.TryNextLine(Short, out var extra), "unexpected line: " + extra);
        Assert.HasCount(1, mcp.Client.AllLines);
    }

    [TestMethod]
    [DataRow("not json")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":1,")]
    public void NotJson_IsParseErrorWithNullId_AndServerContinues(string line)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        mcp.Client.SendRaw(line + "\n");
        var error = ParseLine(mcp.Client.NextLine());

        Assert.AreEqual(-32700, Error(error).Code);
        Assert.AreEqual("Parse error", Error(error).Message);
        Assert.AreEqual(JsonValueKind.Null, error.GetProperty("id").ValueKind);
        Result(mcp.Client.Request("ping"));
    }

    [TestMethod]
    [DataRow("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]", "null")]
    [DataRow("[]", "null")]
    [DataRow("42", "null")]
    [DataRow("\"ping\"", "null")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":true,\"method\":\"ping\"}", "null")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}", "null")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":{},\"method\":\"ping\"}", "null")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":7}", "null")]
    [DataRow("{\"jsonrpc\":\"2.0\",\"id\":3}", "3")]
    public void InvalidRequest_IsMinus32600(string line, string expectedId)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        mcp.Client.SendRaw(line + "\n");
        var error = ParseLine(mcp.Client.NextLine());

        Assert.AreEqual(-32600, Error(error).Code);
        Assert.AreEqual("Invalid Request", Error(error).Message);
        Assert.AreEqual(expectedId, error.GetProperty("id").GetRawText());
        Result(mcp.Client.Request("ping"));
    }

    [TestMethod]
    public void LineOverLimit_IsParseError_AndNextLineWorks()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var huge = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":{\"pad\":\"" + new string('x', JsonRpc.MaxLineBytes) + "\"}}\n";
        mcp.Client.SendRaw(huge);
        var error = ParseLine(mcp.Client.NextLine());

        Assert.AreEqual(-32700, Error(error).Code);
        Assert.AreEqual(JsonValueKind.Null, error.GetProperty("id").ValueKind);
        Result(mcp.Client.Request("ping"));
    }

    [TestMethod]
    public void LineReader_AcceptsLineOfExactlyTheLimit_WithCrLf()
    {
        var limit = 16;
        var exact = new string('a', limit);
        var input = new MemoryStream(Encoding.UTF8.GetBytes(exact + "\r\n" + exact + "b\n" + "ok"));
        var reader = new LineReader(input, limit);

        Assert.IsTrue(reader.TryReadLine(out var first, out var firstOversized));
        Assert.IsFalse(firstOversized);
        Assert.AreEqual(exact, Encoding.UTF8.GetString(first.Span));
        Assert.IsTrue(reader.TryReadLine(out _, out var secondOversized));
        Assert.IsTrue(secondOversized);
        Assert.IsTrue(reader.TryReadLine(out var last, out var lastOversized));
        Assert.IsFalse(lastOversized);
        Assert.AreEqual("ok", Encoding.UTF8.GetString(last.Span));
        Assert.IsFalse(reader.TryReadLine(out _, out _));
    }

    [TestMethod]
    public void LineReader_DropsLeadingBom()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("{}\n")).ToArray();
        var reader = new LineReader(new MemoryStream(bytes));

        Assert.IsTrue(reader.TryReadLine(out var line, out _));
        Assert.AreEqual("{}", Encoding.UTF8.GetString(line.Span));
    }

    [TestMethod]
    public void CrLfInput_IsAccepted_AndOutputUsesLfOnly()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        mcp.Client.SendRaw("{\"jsonrpc\":\"2.0\",\"id\":\"a\",\"method\":\"ping\"}\r\n{\"jsonrpc\":\"2.0\",\"id\":\"b\",\"method\":\"tools/list\"}\r\n");
        var first = mcp.Client.NextLine();
        var second = mcp.Client.NextLine();

        Assert.AreEqual("\"a\"", ParseLine(first).GetProperty("id").GetRawText());
        Assert.AreEqual("\"b\"", ParseLine(second).GetProperty("id").GetRawText());
        Assert.DoesNotContain("\r", first + second);
    }

    [TestMethod]
    public void OutputLines_AreSingleLineJson_WithNonAsciiUnescaped()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        mcp.Client.RequestWithId("\"ідентифікатор\"", "ping");

        var raw = mcp.Client.AllLines.Single();
        Assert.Contains("\"ідентифікатор\"", raw);
        Assert.DoesNotContain("\n", raw);
    }

    [TestMethod]
    public void EndOfInput_ReturnsZero()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);
        Result(mcp.Client.Request("ping"));

        Assert.AreEqual(0, mcp.Stop(TimeSpan.FromSeconds(1)));
    }

    [TestMethod]
    public void FinalLineWithoutNewline_IsHandledBeforeExit()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        mcp.Client.SendRaw("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"ping\"}");
        Assert.AreEqual(0, mcp.Stop(TimeSpan.FromSeconds(1)));
        mcp.Client.Completion.Wait(McpClient.DefaultTimeout);

        Assert.AreEqual("9", ParseLine(mcp.Client.NextLine()).GetProperty("id").GetRawText());
    }

    [TestMethod]
    public void ToolsList_HasSixToolsWithClosedSchemas()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var tools = Result(mcp.Client.Request("tools/list", "{\"cursor\":\"ignored\"}")).GetProperty("tools");

        CollectionAssert.AreEqual(
            new[] { "submit", "show", "wait", "reply", "gate", "reviews" },
            tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToArray());
        foreach (var tool in tools.EnumerateArray())
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));
            var schema = tool.GetProperty("inputSchema");
            Assert.AreEqual("object", schema.GetProperty("type").GetString());
            Assert.IsFalse(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.AreEqual(JsonValueKind.Object, schema.GetProperty("properties").ValueKind);
            Assert.AreEqual(JsonValueKind.Array, schema.GetProperty("required").ValueKind);
        }
    }

    [TestMethod]
    public void ToolsList_Schemas_MatchContract()
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var tools = Result(mcp.Client.Request("tools/list")).GetProperty("tools").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("inputSchema"), StringComparer.Ordinal);

        AssertSchema(tools["submit"], [("summary", "string"), ("target", "string")], ["summary"]);
        AssertSchema(tools["show"], [("review", "string")], []);
        AssertSchema(tools["wait"], [("review", "string"), ("timeout", "integer")], []);
        AssertSchema(tools["reply"], [("thread", "string"), ("message", "string"), ("fixed", "boolean")], ["thread", "message"]);
        AssertSchema(tools["gate"], [], []);
        AssertSchema(tools["reviews"], [], []);
        var timeout = tools["wait"].GetProperty("properties").GetProperty("timeout");
        Assert.AreEqual(0, timeout.GetProperty("minimum").GetInt32());
        Assert.AreEqual(86400, timeout.GetProperty("maximum").GetInt32());
    }

    private static void AssertSchema(JsonElement schema, (string Name, string Type)[] properties, string[] required)
    {
        var actual = schema.GetProperty("properties").EnumerateObject()
            .Select(p => (p.Name, p.Value.GetProperty("type").GetString()!)).ToArray();
        CollectionAssert.AreEqual(properties, actual);
        CollectionAssert.AreEqual(required, schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToArray());
    }

    [TestMethod]
    [DataRow("set_verdict")]
    [DataRow("approve")]
    [DataRow("close")]
    [DataRow("init")]
    [DataRow("Submit")]
    public void ToolsCall_UnknownTool_IsMinus32602(string name)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var (code, message) = Error(mcp.Client.Request("tools/call", "{\"name\":\"" + name + "\",\"arguments\":{}}"));

        Assert.AreEqual(-32602, code);
        Assert.AreEqual("Unknown tool: " + name, message);
    }

    [TestMethod]
    [DataRow(null, "Invalid params: params must be an object")]
    [DataRow("[]", "Invalid params: params must be an object")]
    [DataRow("{}", "Invalid params: name must be a string")]
    [DataRow("{\"name\":3}", "Invalid params: name must be a string")]
    [DataRow("{\"name\":\"show\",\"arguments\":[]}", "Invalid params: arguments must be an object")]
    [DataRow("{\"name\":\"show\",\"arguments\":\"x\"}", "Invalid params: arguments must be an object")]
    public void ToolsCall_BadParams_IsMinus32602(string? paramsJson, string expected)
    {
        using var dir = new TempDir();
        using var mcp = InProcessMcp.Start(dir.Path);

        var (code, message) = Error(mcp.Client.Request("tools/call", paramsJson));

        Assert.AreEqual(-32602, code);
        Assert.AreEqual(expected, message);
    }

    [TestMethod]
    public void HandshakeAndToolsList_InRepository_DoNotCreateArvDirectory()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using var mcp = InProcessMcp.Start(repo.Root);

        Result(mcp.Client.Request("initialize", "{\"protocolVersion\":\"2025-11-25\"}"));
        mcp.Client.Notify("notifications/initialized");
        Result(mcp.Client.Request("tools/list"));
        Result(mcp.Client.Request("ping"));
        Error(mcp.Client.Request("tools/call", "{\"name\":\"set_verdict\"}"));
        Assert.AreEqual(0, mcp.Stop(TimeSpan.FromSeconds(1)));

        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")), ".arv/ must not be created by the handshake or tools/list.");
    }

    [TestMethod]
    public void Server_FormatIsToonUnlessJson()
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();

        Assert.AreEqual(OutputFormat.Toon, new McpServer(input, output, OutputFormat.Human, ".", _ => null).Format);
        Assert.AreEqual(OutputFormat.Toon, new McpServer(input, output, OutputFormat.Toon, ".", _ => null).Format);
        Assert.AreEqual(OutputFormat.Json, new McpServer(input, output, OutputFormat.Json, ".", _ => null).Format);
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    public void Help_PrintsUsage_AndDoesNotStartServer(string flag)
    {
        var (code, stdout, stderr, opened) = RunCommand(["mcp", flag]);

        Assert.AreEqual(0, code, stderr);
        Assert.AreEqual(
            "Usage: arv mcp\n\n"
            + "Runs an MCP server on stdio for coding agents. Tools: submit, show, wait, reply, gate, reviews.\n"
            + "Each tool returns exactly what the matching arv command prints (TOON; JSON with arv --format json mcp).\n"
            + "The server exits when stdin closes.\n",
            stdout);
        Assert.IsFalse(opened, "--help must not open the protocol streams.");
    }

    [TestMethod]
    [DataRow(new[] { "mcp", "x" }, "arv: unexpected argument 'x' for 'mcp'. Run 'arv mcp --help'.\n")]
    [DataRow(new[] { "mcp", "--x" }, "arv: unknown option '--x' for 'mcp'. Run 'arv mcp --help'.\n")]
    public void BadArguments_AreErrors(string[] args, string expected)
    {
        var (code, stdout, stderr, opened) = RunCommand(args);

        Assert.AreEqual(1, code);
        Assert.AreEqual(expected, stderr);
        Assert.AreEqual(string.Empty, stdout);
        Assert.IsFalse(opened);
    }

    [TestMethod]
    public void Command_ServesOnGivenStreams_AndReturnsZeroAtEnd()
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n"));
        var output = new MemoryStream();
        var command = new McpCommand(() => input, () => output);

        var code = Dispatcher.Run(["--format", "json", "mcp"], [command], new ConsoleIo(TextWriter.Null, TextWriter.Null, ".", _ => null, stdoutIsRedirected: true));

        Assert.AreEqual(0, code);
        Assert.AreEqual("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}\n", Encoding.UTF8.GetString(output.ToArray()));
    }

    [TestMethod]
    public void Registry_ListsMcpBetweenInitAndReply()
    {
        var names = CommandRegistry.All.Select(c => c.Name).ToList();

        Assert.AreEqual(names.IndexOf("init") + 1, names.IndexOf("mcp"));
        Assert.AreEqual(names.IndexOf("mcp") + 1, names.IndexOf("reply"));
    }

    private static (int Code, string Stdout, string Stderr, bool Opened) RunCommand(string[] args)
    {
        var opened = false;
        var command = new McpCommand(
            () =>
            {
                opened = true;
                return new MemoryStream();
            },
            () =>
            {
                opened = true;
                return new MemoryStream();
            });
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = Dispatcher.Run(args, [command], new ConsoleIo(stdout, stderr, ".", _ => null, stdoutIsRedirected: true));
        return (code, stdout.ToString(), stderr.ToString(), opened);
    }
}
