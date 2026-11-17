using System.Text;
using System.Text.Json;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Gate;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T010: the real <c>arv gate --hook</c> process (apphost) with the payload shapes agents send
/// (research.md R-HOOK-1…3): Claude Code snake_case, Copilot CLI camelCase (<c>toolArgs</c> as a JSON
/// string) and Copilot PascalCase (snake_case payload), written with a BOM and CRLF line endings. Every
/// run pins the child's git config and clears the project/git variables it could inherit from the
/// developer's shell (this suite may itself run inside an agent session).
/// </summary>
[TestClass]
public sealed class GateHookProcessTests
{
    private const string Commit = "git commit -m x";
    private const string NoReviewMessage =
        "arv gate: no review for branch 'feature'. Next: " + GateReasons.NextSubmit;

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private static Dictionary<string, string?> ChildEnv(TempGitRepo temp, string? claudeProjectDir = null, string? copilotProjectDir = null) =>
        new(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = temp.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
            ["CLAUDE_PROJECT_DIR"] = claudeProjectDir,
            ["COPILOT_PROJECT_DIR"] = copilotProjectDir,
        };

    /// <summary>Indented JSON with CRLF line endings and a UTF-8 BOM, as a Windows agent might write it.</summary>
    private static byte[] BomCrlf(Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            members(w);
            w.WriteEndObject();
        }

        var text = Encoding.UTF8.GetString(buffer.ToArray()).ReplaceLineEndings("\r\n") + "\r\n";
        return [.. Bom, .. Encoding.UTF8.GetBytes(text)];
    }

    private static byte[] Claude(string command, string cwd) => BomCrlf(w =>
    {
        w.WriteString("session_id", "s1");
        w.WriteString("transcript_path", Path.Combine(cwd, "t.jsonl"));
        w.WriteString("cwd", cwd);
        w.WriteString("permission_mode", "default");
        w.WriteString("hook_event_name", "PreToolUse");
        w.WriteString("tool_name", "Bash");
        w.WriteStartObject("tool_input");
        w.WriteString("command", command);
        w.WriteString("description", "run it");
        w.WriteEndObject();
        w.WriteString("tool_use_id", "u1");
    });

    private static byte[] CopilotCamel(string command, string cwd) => BomCrlf(w =>
    {
        w.WriteString("sessionId", "s1");
        w.WriteNumber("timestamp", 1731850000000);
        w.WriteString("cwd", cwd);
        w.WriteString("toolName", "bash");
        w.WriteString("toolArgs", "{\"command\":" + JsonSerializerString(command) + ",\"description\":\"run it\"}");
    });

    private static byte[] CopilotPascal(string command, string cwd) => BomCrlf(w =>
    {
        w.WriteString("hook_event_name", "PreToolUse");
        w.WriteString("session_id", "s1");
        w.WriteNumber("timestamp", 1731850000000);
        w.WriteString("cwd", cwd);
        w.WriteString("tool_name", "bash");
        w.WriteStartObject("tool_input");
        w.WriteString("command", command);
        w.WriteString("mode", "sync");
        w.WriteEndObject();
    });

    /// <summary>A JSON string literal for <paramref name="value"/> (reflection-free).</summary>
    private static string JsonSerializerString(string value)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStringValue(value);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static Func<string, string, byte[]> Payload(string shape) => shape switch
    {
        "claude" => Claude,
        "copilot-camel" => CopilotCamel,
        "copilot-pascal" => CopilotPascal,
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
    };

    private static StdinProcessResult Hook(string workingDir, byte[] payload, IReadOnlyDictionary<string, string?> env) =>
        ArvStdinProcess.Run(workingDir, ["gate", "--hook"], payload, env);

    private static void AssertNoBom(StdinProcessResult result)
    {
        Assert.IsFalse(result.StdoutBytes.AsSpan().StartsWith(Bom), "stdout must not start with a UTF-8 BOM");
        Assert.IsFalse(result.Stdout.StartsWith('﻿'), "stdout must not start with U+FEFF");
    }

    private static string AssertDeny(StdinProcessResult result)
    {
        Assert.AreEqual(2, result.ExitCode, result.Stderr);
        AssertNoBom(result);
        Assert.IsTrue(result.Stdout.EndsWith('\n'), "stdout must end with a newline");
        Assert.AreEqual(1, result.Stdout.Count(c => c == '\n'), "stdout must be one line: " + result.Stdout);
        Assert.IsFalse(result.Stdout.Contains('\r', StringComparison.Ordinal), "stdout must end with LF only");
        using var json = JsonDocument.Parse(result.StdoutBytes);
        var message = json.RootElement.GetProperty("permissionDecisionReason").GetString()!;
        Assert.AreEqual("deny", json.RootElement.GetProperty("permissionDecision").GetString());
        var specific = json.RootElement.GetProperty("hookSpecificOutput");
        Assert.AreEqual("PreToolUse", specific.GetProperty("hookEventName").GetString());
        Assert.AreEqual("deny", specific.GetProperty("permissionDecision").GetString());
        Assert.AreEqual(message, specific.GetProperty("permissionDecisionReason").GetString());
        Assert.AreEqual(message + "\n", result.Stderr);
        return message;
    }

    private static void AssertAllow(StdinProcessResult result)
    {
        Assert.AreEqual(0, result.ExitCode, result.Stdout + result.Stderr);
        Assert.AreEqual(0, result.StdoutBytes.Length, "allow must print nothing: " + result.Stdout);
        Assert.AreEqual(string.Empty, result.Stderr);
    }

    // ---- payload shapes × approval ---------------------------------------------------------

    [TestMethod]
    [DataRow("claude")]
    [DataRow("copilot-camel")]
    [DataRow("copilot-pascal")]
    public void Unapproved_CommitIsDenied(string shape)
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");

        var result = Hook(repo.Repo.Root, Payload(shape)(Commit, repo.Repo.Root), ChildEnv(repo.Temp));

        Assert.AreEqual(NoReviewMessage, AssertDeny(result));
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    [DataRow("claude")]
    [DataRow("copilot-camel")]
    [DataRow("copilot-pascal")]
    public void Approved_CommitIsAllowed(string shape)
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Approve();

        var result = Hook(repo.Repo.Root, Payload(shape)("git add -A && git commit -m x", repo.Repo.Root), ChildEnv(repo.Temp));

        AssertAllow(result);
    }

    [TestMethod]
    [DataRow("claude")]
    [DataRow("copilot-camel")]
    [DataRow("copilot-pascal")]
    public void Approved_ChangedFileIsDenied(string shape)
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("a.txt", "a\n");
        repo.Submit();
        repo.Approve();
        repo.Temp.WriteFile("a.txt", "changed\n");

        var result = Hook(repo.Repo.Root, Payload(shape)("git add -A && git commit -m x", repo.Repo.Root), ChildEnv(repo.Temp));

        StringAssert.StartsWith(
            AssertDeny(result),
            "arv gate: the commit would not contain exactly the approved state of review r_1 round 1.",
            StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("claude")]
    [DataRow("copilot-camel")]
    public void NoGatedAction_IsAllowedWithoutArv(string shape)
    {
        using var repo = new GateRepo();

        AssertAllow(Hook(repo.Repo.Root, Payload(shape)("ls -la", repo.Repo.Root), ChildEnv(repo.Temp)));
        Assert.IsFalse(Directory.Exists(repo.Temp.PathOf(".arv")));
    }

    [TestMethod]
    public void InvalidJson_IsDeniedWithCodeTwo()
    {
        using var repo = new GateRepo();

        var message = AssertDeny(Hook(repo.Repo.Root, [.. Bom, .. "{oops\r\n"u8.ToArray()], ChildEnv(repo.Temp)));

        StringAssert.StartsWith(message, "arv gate: the arv gate failed: ", StringComparison.Ordinal);
    }

    [TestMethod]
    public void FormatOptionDoesNotChangeHookOutput()
    {
        using var repo = new GateRepo();
        var payload = Claude(Commit, repo.Repo.Root);

        var plain = Hook(repo.Repo.Root, payload, ChildEnv(repo.Temp));
        var json = ArvStdinProcess.Run(repo.Repo.Root, ["--format", "json", "gate", "--hook"], payload, ChildEnv(repo.Temp));

        AssertDeny(plain);
        Assert.AreEqual(plain.Stdout, json.Stdout);
        Assert.AreEqual(plain.Stderr, json.Stderr);
        Assert.AreEqual(plain.ExitCode, json.ExitCode);
    }

    // ---- project directory from the environment, paths with spaces (R-SCOPE-1) -------------

    [TestMethod]
    [DataRow("CLAUDE_PROJECT_DIR")]
    [DataRow("COPILOT_PROJECT_DIR")]
    public void ProjectDirWithSpace_LinkedWorktreeIsSameProject(string variable)
    {
        using var repo = new GateRepo();
        var worktree = Path.Combine(repo.Temp.BaseDirectory, "proj with space");
        repo.Temp.RunGit("worktree", "add", "--quiet", "-b", "wt-branch", worktree);
        var env = ChildEnv(repo.Temp);
        env[variable] = worktree;

        // The command runs in the main work tree; the project (with a space) is its linked worktree.
        var result = Hook(repo.Repo.Root, Claude(Commit, repo.Repo.Root), env);

        Assert.AreEqual(NoReviewMessage, AssertDeny(result));
    }

    [TestMethod]
    [DataRow("CLAUDE_PROJECT_DIR")]
    [DataRow("COPILOT_PROJECT_DIR")]
    public void ProjectDirWithSpace_ForeignProjectLetsThisRepositoryPass(string variable)
    {
        using var repo = new GateRepo();
        var foreign = Path.Combine(repo.Temp.BaseDirectory, "foreign with space");
        Directory.CreateDirectory(foreign);
        repo.Temp.RunGitIn(foreign, "init", "--quiet");
        var env = ChildEnv(repo.Temp);
        env[variable] = foreign;

        AssertAllow(Hook(repo.Repo.Root, Claude(Commit, repo.Repo.Root), env));
    }

    [TestMethod]
    public void CwdWithSpace_CdAndCommitInProjectIsDenied()
    {
        using var repo = new GateRepo();
        repo.Temp.WriteFile("dir with space/b.txt", "b\n");
        var sub = repo.Temp.PathOf("dir with space");

        var result = Hook(sub, Claude("cd .. && git commit -m x", sub), ChildEnv(repo.Temp, claudeProjectDir: repo.Repo.Root));

        Assert.AreEqual(NoReviewMessage, AssertDeny(result));
    }

    [TestMethod]
    public void EditProtectedFile_IsDenied()
    {
        using var repo = new GateRepo();
        var payload = BomCrlf(w =>
        {
            w.WriteString("hook_event_name", "PreToolUse");
            w.WriteString("cwd", repo.Repo.Root);
            w.WriteString("tool_name", "Write");
            w.WriteStartObject("tool_input");
            w.WriteString("file_path", repo.Temp.PathOf(".claude/settings.local.json"));
            w.WriteString("content", "{\"disableAllHooks\":true}");
            w.WriteEndObject();
        });

        var message = AssertDeny(Hook(repo.Repo.Root, payload, ChildEnv(repo.Temp, claudeProjectDir: repo.Repo.Root)));

        Assert.AreEqual(
            "arv gate: arv protects agent hook configuration ('.claude/settings.local.json'). Next: " + GateReasons.NextAskHuman,
            message);
    }
}
