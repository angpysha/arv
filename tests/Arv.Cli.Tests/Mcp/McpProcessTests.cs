using System.Diagnostics;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests.Mcp;

/// <summary><c>arv mcp</c> as a real process (T007): clean stdout, no BOM, exit 0 within 1 s of stdin closing.</summary>
[TestClass]
public sealed class McpProcessTests
{
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(1);

    [TestMethod]
    public void Handshake_ToolsList_CloseStdin_ExitsZeroWithinOneSecond()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        using var mcp = McpProcess.Start(repo.Root);

        var init = mcp.Client.RequestWithId("\"server-discover-probe-1\"", "server/discover");
        Assert.AreEqual(-32601, init.GetProperty("error").GetProperty("code").GetInt32());
        var initialize = mcp.Client.RequestWithId("0", "initialize", "{\"protocolVersion\":\"2025-11-25\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}");
        Assert.AreEqual("2025-11-25", initialize.GetProperty("result").GetProperty("protocolVersion").GetString());
        mcp.Client.Notify("notifications/initialized");
        var tools = mcp.Client.Request("tools/list");
        Assert.AreEqual(6, tools.GetProperty("result").GetProperty("tools").GetArrayLength());

        var stopwatch = Stopwatch.StartNew();
        mcp.CloseStdin();
        var code = mcp.WaitForExit(TimeSpan.FromSeconds(30));
        stopwatch.Stop();

        Assert.AreEqual(0, code, mcp.Stderr);
        Assert.IsLessThanOrEqualTo(ExitLimit, stopwatch.Elapsed, $"exit took {stopwatch.Elapsed}");
        Assert.AreEqual(string.Empty, mcp.Stderr);
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")), "the handshake must not create .arv/.");
    }

    [TestMethod]
    public void Stdout_HasOnlyJsonRpcLines_WithoutBom()
    {
        using var dir = new TempDir();
        using var mcp = McpProcess.Start(dir.Path, ["--format", "json"]);

        mcp.Client.Request("initialize", "{\"protocolVersion\":\"2024-11-05\"}");
        mcp.Client.Request("ping");
        mcp.Client.SendRaw("garbage\r\n");
        mcp.Client.NextLine();
        mcp.Client.Request("tools/call", "{\"name\":\"nope\"}");
        mcp.CloseStdin();
        Assert.AreEqual(0, mcp.WaitForExit(TimeSpan.FromSeconds(30)), mcp.Stderr);

        var lines = mcp.Client.AllLines;
        Assert.HasCount(4, lines);
        Assert.IsFalse(lines[0].StartsWith('﻿'), "stdout must not start with a BOM.");
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            Assert.AreEqual("2.0", doc.RootElement.GetProperty("jsonrpc").GetString(), line);
        }

        Assert.AreEqual(string.Empty, mcp.Stderr);
    }

    [TestMethod]
    public void StdinClosedImmediately_ExitsZero()
    {
        using var dir = new TempDir();
        using var mcp = McpProcess.Start(dir.Path);

        mcp.CloseStdin();

        Assert.AreEqual(0, mcp.WaitForExit(TimeSpan.FromSeconds(30)), mcp.Stderr);
        Assert.IsEmpty(mcp.Client.AllLines);
        Assert.AreEqual(string.Empty, mcp.Stderr);
    }
}
