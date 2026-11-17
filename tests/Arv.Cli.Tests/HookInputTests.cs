using System.Text;
using System.Text.Json;
using Arv.Cli.Hooks;

namespace Arv.Cli.Tests;

/// <summary>T005: hook stdin parsing (FR-006, FR-007) and the deny output contract (FR-008, R-OUT-1).</summary>
[TestClass]
public sealed class HookInputTests
{
    private static HookEvent Parse(string json) => HookInput.Parse(Encoding.UTF8.GetBytes(json));

    private static void AssertEvent(HookEvent e, string? tool, string? cwd, string[] texts, string[] paths)
    {
        Assert.AreEqual(tool, e.ToolName);
        Assert.AreEqual(cwd, e.Cwd);
        CollectionAssert.AreEqual(texts, e.Texts.ToArray());
        CollectionAssert.AreEqual(paths, e.Paths.ToArray());
    }

    [TestMethod]
    public void Claude_Bash()
    {
        var e = Parse("""{"session_id":"s","transcript_path":"/t","cwd":"/r","permission_mode":"default","hook_event_name":"PreToolUse","tool_name":"Bash","tool_input":{"command":"git commit -m x","description":"commit"},"tool_use_id":"u"}""");
        AssertEvent(e, "Bash", "/r", ["git commit -m x"], []);
    }

    [TestMethod]
    public void Claude_Edit_FilePath()
    {
        var e = Parse("""{"session_id":"s","cwd":"/r","hook_event_name":"PreToolUse","tool_name":"Edit","tool_input":{"file_path":"/r/.claude/settings.json","old_string":"a","new_string":"b","replace_all":false},"tool_use_id":"u"}""");
        AssertEvent(e, "Edit", "/r", [], ["/r/.claude/settings.json"]);
    }

    [TestMethod]
    public void Claude_MultiEdit_WithEditsArray_IgnoresUnknownFields()
    {
        var e = Parse("""{"cwd":"/r","tool_name":"MultiEdit","tool_input":{"file_path":"a.txt","edits":[{"old_string":"a","new_string":"b"}]}}""");
        AssertEvent(e, "MultiEdit", "/r", [], ["a.txt"]);
    }

    [TestMethod]
    public void Claude_Monitor_Command()
    {
        var e = Parse("""{"cwd":"/r","hook_event_name":"PreToolUse","tool_name":"Monitor","tool_input":{"command":"git push","description":"watch","timeout_ms":1000}}""");
        AssertEvent(e, "Monitor", "/r", ["git push"], []);
    }

    [TestMethod]
    public void Claude_PowerShell_Command()
    {
        var e = Parse("""{"cwd":"C:\\repo","hook_event_name":"PreToolUse","tool_name":"PowerShell","tool_input":{"command":"git commit -m \"x\"; gh pr create"}}""");
        AssertEvent(e, "PowerShell", "C:\\repo", ["git commit -m \"x\"; gh pr create"], []);
    }

    [TestMethod]
    public void CopilotCamelCase_ToolArgsAsJsonString()
    {
        var e = Parse("""{"sessionId":"s","timestamp":1731850000000,"cwd":"/r","toolName":"bash","toolArgs":"{\"command\":\"git commit -m x\",\"description\":\"c\",\"mode\":\"sync\"}"}""");
        AssertEvent(e, "bash", "/r", ["git commit -m x"], []);
    }

    [TestMethod]
    public void CopilotCamelCase_ToolArgsAsObject()
    {
        var e = Parse("""{"sessionId":"s","cwd":"/r","toolName":"edit","toolArgs":{"path":"/r/AGENTS.md","old_str":"a","new_str":"b"}}""");
        AssertEvent(e, "edit", "/r", [], ["/r/AGENTS.md"]);
    }

    [TestMethod]
    public void CopilotPascalCase_SnakeCasePayload()
    {
        var e = Parse("""{"hook_event_name":"PreToolUse","session_id":"s","timestamp":1731850000000,"cwd":"/r","tool_name":"bash","tool_input":{"command":"git push origin main","description":"push","mode":"sync"}}""");
        AssertEvent(e, "bash", "/r", ["git push origin main"], []);
    }

    [TestMethod]
    public void VsCode_RunInTerminal()
    {
        var e = Parse("""{"timestamp":"2026-11-17T10:00:00.000Z","hook_event_name":"PreToolUse","session_id":"s","cwd":"/r","tool_name":"run_in_terminal","tool_input":{"command":"gh pr create --fill","explanation":"open PR","isBackground":false},"tool_use_id":"u"}""");
        AssertEvent(e, "run_in_terminal", "/r", ["gh pr create --fill"], []);
    }

    [TestMethod]
    public void WriteBash_Input()
    {
        var e = Parse("""{"sessionId":"s","cwd":"/r","toolName":"write_bash","toolArgs":"{\"shellId\":\"1\",\"input\":\"git commit -m x\\n\",\"delay\":5}"}""");
        AssertEvent(e, "write_bash", "/r", ["git commit -m x\n"], []);
    }

    [TestMethod]
    public void CommandThenInput_AllPathKeys_InOrder()
    {
        var e = Parse("""{"tool_name":"x","tool_input":{"input":"b","command":"a","filePath":"p3","path":"p2","file_path":"p1"}}""");
        AssertEvent(e, "x", null, ["a", "b"], ["p1", "p2", "p3"]);
    }

    [TestMethod]
    public void EmptyAndNonStringValues_AreIgnored()
    {
        var e = Parse("""{"tool_name":7,"cwd":null,"tool_input":{"command":"","input":["a"],"file_path":42,"path":null,"filePath":{"x":1}}}""");
        AssertEvent(e, null, null, [], []);
    }

    [TestMethod]
    public void CrlfWhitespace_IsAccepted()
    {
        var e = Parse("{\r\n  \"cwd\": \"/r\",\r\n  \"tool_name\": \"Bash\",\r\n  \"tool_input\": {\r\n    \"command\": \"git commit -m x\"\r\n  }\r\n}\r\n");
        AssertEvent(e, "Bash", "/r", ["git commit -m x"], []);
    }

    [TestMethod]
    public void Utf8Bom_IsSkipped()
    {
        var body = Encoding.UTF8.GetBytes("""{"cwd":"/р","tool_name":"Bash","tool_input":{"command":"echo привіт"}}""");
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray();
        AssertEvent(HookInput.Parse(bytes), "Bash", "/р", ["echo привіт"], []);
    }

    [TestMethod]
    public void MissingToolArgs_GivesEmptyLists()
    {
        AssertEvent(Parse("""{"tool_name":"Read","cwd":"/r"}"""), "Read", "/r", [], []);
        AssertEvent(Parse("{}"), null, null, [], []);
        AssertEvent(Parse("""{"toolName":"x","toolArgs":null}"""), "x", null, [], []);
    }

    [TestMethod]
    public void InvalidJson_Throws()
    {
        var ex = Assert.ThrowsExactly<FormatException>(() => Parse("""{"tool_name":"Bash",""" ));
        Assert.IsInstanceOfType<JsonException>(ex.InnerException);
        Assert.ThrowsExactly<FormatException>(() => Parse(""));
        Assert.ThrowsExactly<FormatException>(() => HookInput.Parse([0xEF, 0xBB, 0xBF]));
    }

    [TestMethod]
    public void NonObjectRoot_Throws()
    {
        Assert.ThrowsExactly<FormatException>(() => Parse("""[{"tool_name":"Bash"}]"""));
        Assert.ThrowsExactly<FormatException>(() => Parse("\"text\""));
        Assert.ThrowsExactly<FormatException>(() => Parse("null"));
    }

    [TestMethod]
    public void ToolArgsStringNotJsonObject_Throws()
    {
        Assert.ThrowsExactly<FormatException>(() => Parse("""{"toolName":"bash","toolArgs":"git commit"}"""));
        Assert.ThrowsExactly<FormatException>(() => Parse("""{"toolName":"bash","toolArgs":"[1,2]"}"""));
        Assert.ThrowsExactly<FormatException>(() => Parse("""{"toolName":"bash","toolArgs":""}"""));
    }

    [TestMethod]
    public void Deny_ExactOutput()
    {
        var (stdout, stderr) = HookResponse.Deny("no approved review for this repository.", "Run arv submit -m <summary>.");
        const string m = "arv gate: no approved review for this repository. Next: Run arv submit -m <summary>.";
        Assert.AreEqual(
            "{\"permissionDecision\":\"deny\",\"permissionDecisionReason\":\"" + m + "\",\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"deny\",\"permissionDecisionReason\":\"" + m + "\"}}\n",
            stdout);
        Assert.AreEqual(m + "\n", stderr);
    }

    [TestMethod]
    public void Deny_QuotesAndCyrillic_SingleLine_RoundTrips()
    {
        const string reason = "the arv gate failed: файл \"a b\" не знайдено.";
        const string next = "Fix the problem or ask the human.";
        var (stdout, stderr) = HookResponse.Deny(reason, next);
        var m = HookResponse.Prefix + reason + " Next: " + next;

        Assert.IsTrue(stdout.EndsWith('\n'));
        Assert.AreEqual(-1, stdout.AsSpan(0, stdout.Length - 1).IndexOfAny('\n', '\r'));
        Assert.IsFalse(stdout.StartsWith('\uFEFF'));
        StringAssert.Contains(stdout, "файл \\\"a b\\\" не знайдено", StringComparison.Ordinal);
        Assert.AreEqual(m + "\n", stderr);

        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.AreEqual("deny", root.GetProperty("permissionDecision").GetString());
        Assert.AreEqual(m, root.GetProperty("permissionDecisionReason").GetString());
        var specific = root.GetProperty("hookSpecificOutput");
        Assert.AreEqual("PreToolUse", specific.GetProperty("hookEventName").GetString());
        Assert.AreEqual("deny", specific.GetProperty("permissionDecision").GetString());
        Assert.AreEqual(m, specific.GetProperty("permissionDecisionReason").GetString());
    }
}
