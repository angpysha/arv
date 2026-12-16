using System.Text;
using System.Text.Json;
using Arv.Cli.Init;
using Arv.Cli.Tests.TestSupport;
using Arv.Core;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>T011: the files <c>arv init</c> writes (FR-026…FR-031, R-INIT-1, contracts/hook-files.md — byte for byte).</summary>
[TestClass]
public sealed class InitFilesTests
{
    private const string Deny =
        "{\"permissionDecision\":\"deny\",\"permissionDecisionReason\":\"arv gate: arv is not on PATH. Next: Install arv or ask the human.\","
        + "\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"deny\","
        + "\"permissionDecisionReason\":\"arv gate: arv is not on PATH. Next: Install arv or ask the human.\"}}";

    private const string CanonicalSettings =
        "{\n"
        + "  \"hooks\": {\n"
        + "    \"PreToolUse\": [\n"
        + "      {\n"
        + "        \"matcher\": \"Bash|PowerShell|Monitor|Edit|Write|MultiEdit|NotebookEdit\",\n"
        + "        \"hooks\": [\n"
        + "          {\n"
        + "            \"type\": \"command\",\n"
        + "            \"command\": \"arv gate --hook\",\n"
        + "            \"timeout\": 30\n"
        + "          }\n"
        + "        ]\n"
        + "      }\n"
        + "    ]\n"
        + "  }\n"
        + "}\n";

    private const string AgentsBlock =
        "<!-- arv:begin -->\n"
        + "## Code review with arv\n"
        + "\n"
        + "This repository gates commits, pushes and pull requests on human review through `arv`.\n"
        + "\n"
        + "1. When a change is ready, run `arv submit -m \"<summary>\"`.\n"
        + "2. Wait for the verdict with `arv show` (or `arv wait`). Fix every open thread, reply with\n"
        + "   `arv reply <thread> -m \"<text>\"`, and submit again.\n"
        + "3. After approval, commit exactly the approved files without editing anything:\n"
        + "   `git add -A && git commit -m \"<message>\"`, then `git push` and `gh pr create`. If the human asked\n"
        + "   to commit only some of them, stage just those: `git add <files> && git commit -m \"<message>\"`.\n"
        + "4. `arv gate` tells you whether the current state is approved. The agent hooks block any commit,\n"
        + "   push or pull request that does not match the approved state; do not try to work around them and do\n"
        + "   not edit `.claude/settings*.json`, `.github/hooks/` or `.github/copilot/settings*.json`.\n"
        + "<!-- arv:end -->\n";

    private const string GitignoreBlock =
        "# arv:begin\n"
        + "/.arv/arv.db\n"
        + "/.arv/arv.db-wal\n"
        + "/.arv/arv.db-shm\n"
        + "/.arv/daemon.json\n"
        + "# arv:end\n";

    private const string PrePush =
        "#!/bin/sh\n"
        + "# arv:pre-push (installed by arv init --git-hook; remove this file to disable)\n"
        + "exec arv gate --pre-push \"$@\"\n";

    private static string CopilotExpected()
    {
        var escapedDeny = Deny.Replace("\"", "\\\"", StringComparison.Ordinal);
        return "{\n"
            + "  \"version\": 1,\n"
            + "  \"hooks\": {\n"
            + "    \"PreToolUse\": [\n"
            + "      {\n"
            + "        \"type\": \"command\",\n"
            + "        \"bash\": \"if ! command -v arv >/dev/null 2>&1; then printf '%s\\\\n' '" + escapedDeny
            + "'; echo 'arv gate: arv is not on PATH. Next: Install arv or ask the human.' >&2; exit 0; fi; arv gate --hook; rc=$?; [ $rc -eq 2 ] && exit 0; exit $rc\",\n"
            + "        \"powershell\": \"if (-not (Get-Command arv -ErrorAction SilentlyContinue)) { Write-Output '" + escapedDeny
            + "'; [Console]::Error.WriteLine('arv gate: arv is not on PATH. Next: Install arv or ask the human.'); exit 0 }; arv gate --hook; if ($LASTEXITCODE -eq 2) { exit 0 }; exit $LASTEXITCODE\",\n"
            + "        \"timeoutSec\": 30\n"
            + "      }\n"
            + "    ]\n"
            + "  }\n"
            + "}\n";
    }

    private static string Read(string path) => File.ReadAllText(path, new UTF8Encoding(false));

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(text));
    }

    private static string SettingsPath(string root) => Path.Combine(root, ".claude", "settings.json");

    // ---------------- templates ----------------

    [TestMethod]
    public void MissingArvDenyJson_IsDenyAtBothLevels_WithoutSingleQuotes()
    {
        Assert.AreEqual(Deny, HookTemplates.MissingArvDenyJson);
        Assert.IsFalse(HookTemplates.MissingArvDenyJson.Contains('\'', StringComparison.Ordinal));
        using var doc = JsonDocument.Parse(HookTemplates.MissingArvDenyJson);
        Assert.AreEqual("deny", doc.RootElement.GetProperty("permissionDecision").GetString());
        var specific = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.AreEqual("deny", specific.GetProperty("permissionDecision").GetString());
        Assert.AreEqual("PreToolUse", specific.GetProperty("hookEventName").GetString());
        Assert.AreEqual(
            doc.RootElement.GetProperty("permissionDecisionReason").GetString(),
            specific.GetProperty("permissionDecisionReason").GetString());
    }

    [TestMethod]
    public void CopilotHooksJson_ParsesAndEmbedsCommands()
    {
        using var doc = JsonDocument.Parse(HookTemplates.CopilotHooksJson("\n"));
        var entry = doc.RootElement.GetProperty("hooks").GetProperty("PreToolUse")[0];
        Assert.AreEqual(HookTemplates.CopilotBashCommand, entry.GetProperty("bash").GetString());
        Assert.AreEqual(HookTemplates.CopilotPowerShellCommand, entry.GetProperty("powershell").GetString());
        Assert.IsTrue(entry.GetProperty("bash").GetString()!.Contains("printf '%s\\n' '" + Deny + "'", StringComparison.Ordinal));
    }

    // ---------------- .claude/settings.json ----------------

    [TestMethod]
    public void Settings_NewFile_IsCanonical()
    {
        using var dir = new TempDir();
        var result = ClaudeSettingsFile.Install(dir.Path);
        Assert.AreEqual(new InstallResult(".claude/settings.json", InstallAction.Created), result);
        Assert.AreEqual(CanonicalSettings, Read(SettingsPath(dir.Path)));

        var again = ClaudeSettingsFile.Install(dir.Path);
        Assert.AreEqual(InstallAction.Unchanged, again.Action);
        Assert.AreEqual(CanonicalSettings, Read(SettingsPath(dir.Path)));
    }

    [TestMethod]
    public void Settings_MergesKeepingForeignKeysAndHooks()
    {
        using var dir = new TempDir();
        var original =
            "{\n"
            + "  \"permissions\": { \"allow\": [\"Bash(ls)\"] },\n"
            + "  \"hooks\": {\n"
            + "    \"PreToolUse\": [\n"
            + "      { \"matcher\": \"Bash\", \"hooks\": [ { \"type\": \"command\", \"command\": \"./lint.sh\" } ] }\n"
            + "    ],\n"
            + "    \"Stop\": [ { \"hooks\": [ { \"type\": \"command\", \"command\": \"echo ünï\" } ] } ]\n"
            + "  },\n"
            + "  \"model\": \"x\"\n"
            + "}\n";
        Write(SettingsPath(dir.Path), original);

        Assert.AreEqual(InstallAction.Updated, ClaudeSettingsFile.Install(dir.Path).Action);
        var merged = Read(SettingsPath(dir.Path));
        var expected =
            "{\n"
            + "  \"permissions\": {\n"
            + "    \"allow\": [\n"
            + "      \"Bash(ls)\"\n"
            + "    ]\n"
            + "  },\n"
            + "  \"hooks\": {\n"
            + "    \"PreToolUse\": [\n"
            + "      {\n"
            + "        \"matcher\": \"Bash\",\n"
            + "        \"hooks\": [\n"
            + "          {\n"
            + "            \"type\": \"command\",\n"
            + "            \"command\": \"./lint.sh\"\n"
            + "          }\n"
            + "        ]\n"
            + "      },\n"
            + "      {\n"
            + "        \"matcher\": \"Bash|PowerShell|Monitor|Edit|Write|MultiEdit|NotebookEdit\",\n"
            + "        \"hooks\": [\n"
            + "          {\n"
            + "            \"type\": \"command\",\n"
            + "            \"command\": \"arv gate --hook\",\n"
            + "            \"timeout\": 30\n"
            + "          }\n"
            + "        ]\n"
            + "      }\n"
            + "    ],\n"
            + "    \"Stop\": [\n"
            + "      {\n"
            + "        \"hooks\": [\n"
            + "          {\n"
            + "            \"type\": \"command\",\n"
            + "            \"command\": \"echo ünï\"\n"
            + "          }\n"
            + "        ]\n"
            + "      }\n"
            + "    ]\n"
            + "  },\n"
            + "  \"model\": \"x\"\n"
            + "}\n";
        Assert.AreEqual(expected, merged);

        var bytes = File.ReadAllBytes(SettingsPath(dir.Path));
        Assert.AreEqual(InstallAction.Unchanged, ClaudeSettingsFile.Install(dir.Path).Action);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(SettingsPath(dir.Path)));
    }

    [TestMethod]
    public void Settings_AddsHooksAndPreToolUseWhenMissing()
    {
        using var dir = new TempDir();
        Write(SettingsPath(dir.Path), "{ \"model\": \"x\", \"hooks\": { } }\n");
        Assert.AreEqual(InstallAction.Updated, ClaudeSettingsFile.Install(dir.Path).Action);
        using var doc = JsonDocument.Parse(Read(SettingsPath(dir.Path)));
        Assert.AreEqual("x", doc.RootElement.GetProperty("model").GetString());
        Assert.AreEqual(1, doc.RootElement.GetProperty("hooks").GetProperty("PreToolUse").GetArrayLength());
    }

    [TestMethod]
    public void Settings_ReplacesOutdatedArvEntryInPlace()
    {
        using var dir = new TempDir();
        Write(
            SettingsPath(dir.Path),
            "{\"hooks\":{\"PreToolUse\":["
            + "{\"matcher\":\"Bash\",\"hooks\":[{\"type\":\"command\",\"command\":\"  arv gate --hook --old\",\"timeout\":10}]},"
            + "{\"matcher\":\"Edit\",\"hooks\":[{\"type\":\"command\",\"command\":\"other\"}]}"
            + "]}}");

        Assert.AreEqual(InstallAction.Updated, ClaudeSettingsFile.Install(dir.Path).Action);
        using var doc = JsonDocument.Parse(Read(SettingsPath(dir.Path)));
        var pre = doc.RootElement.GetProperty("hooks").GetProperty("PreToolUse");
        Assert.AreEqual(2, pre.GetArrayLength());
        Assert.AreEqual(HookTemplates.ClaudeMatcher, pre[0].GetProperty("matcher").GetString());
        Assert.AreEqual(30, pre[0].GetProperty("hooks")[0].GetProperty("timeout").GetInt32());
        Assert.AreEqual("arv gate --hook", pre[0].GetProperty("hooks")[0].GetProperty("command").GetString());
        Assert.AreEqual("other", pre[1].GetProperty("hooks")[0].GetProperty("command").GetString());
    }

    [TestMethod]
    public void Settings_CanonicalEntryAlreadyPresent_FileUntouched()
    {
        using var dir = new TempDir();
        var original =
            "// my settings\n{\"hooks\":{\"PreToolUse\":[{\"matcher\":\"" + HookTemplates.ClaudeMatcher
            + "\",\"hooks\":[{\"type\":\"command\",\"command\":\"arv gate --hook\",\"timeout\":30}]},]}}";
        Write(SettingsPath(dir.Path), original);
        Assert.AreEqual(InstallAction.Unchanged, ClaudeSettingsFile.Install(dir.Path).Action);
        Assert.AreEqual(original, Read(SettingsPath(dir.Path)));
    }

    [TestMethod]
    public void Settings_CrlfStaysCrlf()
    {
        using var dir = new TempDir();
        Write(SettingsPath(dir.Path), "{\r\n  \"model\": \"x\"\r\n}\r\n");
        Assert.AreEqual(InstallAction.Updated, ClaudeSettingsFile.Install(dir.Path).Action);
        var text = Read(SettingsPath(dir.Path));
        Assert.IsTrue(text.EndsWith("}\r\n", StringComparison.Ordinal));
        Assert.AreEqual(0, text.Replace("\r\n", string.Empty, StringComparison.Ordinal).Count(c => c == '\n'));
        Assert.AreEqual(
            "{\n  \"model\": \"x\",\n" + CanonicalSettings[2..],
            text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Settings_BomIsKept()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, ".claude"));
        File.WriteAllBytes(SettingsPath(dir.Path), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{}\n")]);
        ClaudeSettingsFile.Install(dir.Path);
        var bytes = File.ReadAllBytes(SettingsPath(dir.Path));
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.AreEqual(CanonicalSettings, Encoding.UTF8.GetString(bytes[3..]));
    }

    [TestMethod]
    public void Settings_CommentsAndTrailingCommasAccepted()
    {
        using var dir = new TempDir();
        Write(SettingsPath(dir.Path), "{\n  // comment\n  \"model\": \"x\", /* block */\n  \"hooks\": { \"PreToolUse\": [], },\n}\n");
        Assert.AreEqual(InstallAction.Updated, ClaudeSettingsFile.Install(dir.Path).Action);
        using var doc = JsonDocument.Parse(Read(SettingsPath(dir.Path)));
        Assert.AreEqual("x", doc.RootElement.GetProperty("model").GetString());
        Assert.AreEqual(1, doc.RootElement.GetProperty("hooks").GetProperty("PreToolUse").GetArrayLength());
    }

    [TestMethod]
    public void Settings_InvalidJson_ThrowsAndLeavesFile()
    {
        using var dir = new TempDir();
        const string broken = "{ \"hooks\": ";
        Write(SettingsPath(dir.Path), broken);
        var e = Assert.ThrowsExactly<ArvException>(() => ClaudeSettingsFile.Install(dir.Path));
        StringAssert.StartsWith(e.Message, "cannot update '.claude/settings.json': invalid JSON (");
        StringAssert.EndsWith(e.Message, "); fix it and run arv init again.");
        Assert.AreEqual(broken, Read(SettingsPath(dir.Path)));
    }

    [TestMethod]
    [DataRow("{\"hooks\":[]}", "cannot update '.claude/settings.json': 'hooks' is not an object.")]
    [DataRow("{\"hooks\":null}", "cannot update '.claude/settings.json': 'hooks' is not an object.")]
    [DataRow("{\"hooks\":{\"PreToolUse\":{}}}", "cannot update '.claude/settings.json': 'PreToolUse' is not an array.")]
    [DataRow("[]", "cannot update '.claude/settings.json': the top-level value is not an object.")]
    public void Settings_WrongTypes_Throw(string content, string message)
    {
        using var dir = new TempDir();
        Write(SettingsPath(dir.Path), content);
        var e = Assert.ThrowsExactly<ArvException>(() => ClaudeSettingsFile.Install(dir.Path));
        Assert.AreEqual(message, e.Message);
        Assert.AreEqual(content, Read(SettingsPath(dir.Path)));
    }

    // ---------------- .github/hooks/arv.json ----------------

    [TestMethod]
    public void Copilot_NewFile_IsCanonical_AndIdempotent()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ".github", "hooks", "arv.json");
        Assert.AreEqual(new InstallResult(".github/hooks/arv.json", InstallAction.Created), CopilotHooksFile.Install(dir.Path));
        Assert.AreEqual(CopilotExpected(), Read(path));
        Assert.AreEqual(InstallAction.Unchanged, CopilotHooksFile.Install(dir.Path).Action);

        Write(path, "{\"version\":1}");
        Assert.AreEqual(InstallAction.Updated, CopilotHooksFile.Install(dir.Path).Action);
        Assert.AreEqual(CopilotExpected(), Read(path));
    }

    [TestMethod]
    public void Copilot_CrlfFileStaysCrlf()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ".github", "hooks", "arv.json");
        Write(path, "{\r\n}\r\n");
        Assert.AreEqual(InstallAction.Updated, CopilotHooksFile.Install(dir.Path).Action);
        Assert.AreEqual(CopilotExpected().Replace("\n", "\r\n", StringComparison.Ordinal), Read(path));
        Assert.AreEqual(InstallAction.Unchanged, CopilotHooksFile.Install(dir.Path).Action);
    }

    // ---------------- AGENTS.md / .gitignore ----------------

    private static InstallResult InstallAgents(string root) =>
        MarkedBlock.Install(root, "AGENTS.md", HookTemplates.AgentsBeginMarker, HookTemplates.AgentsEndMarker, HookTemplates.AgentsBlockBody);

    private static InstallResult InstallGitignore(string root) =>
        MarkedBlock.Install(root, ".gitignore", HookTemplates.GitignoreBeginMarker, HookTemplates.GitignoreEndMarker, HookTemplates.GitignoreBlockBody);

    [TestMethod]
    public void Agents_Create()
    {
        using var dir = new TempDir();
        Assert.AreEqual(new InstallResult("AGENTS.md", InstallAction.Created), InstallAgents(dir.Path));
        Assert.AreEqual(AgentsBlock, Read(Path.Combine(dir.Path, "AGENTS.md")));
        Assert.AreEqual(InstallAction.Unchanged, InstallAgents(dir.Path).Action);
    }

    [TestMethod]
    [DataRow("# Project\n\nRules.", "# Project\n\nRules.\n\n")]
    [DataRow("# Project\n\nRules.\n", "# Project\n\nRules.\n\n")]
    [DataRow("# Project\n\nRules.\n\n", "# Project\n\nRules.\n\n")]
    public void Agents_AppendAfterBlankLine(string original, string expectedPrefix)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "AGENTS.md");
        Write(path, original);
        Assert.AreEqual(InstallAction.Updated, InstallAgents(dir.Path).Action);
        Assert.AreEqual(expectedPrefix + AgentsBlock, Read(path));
        Assert.AreEqual(InstallAction.Unchanged, InstallAgents(dir.Path).Action);
    }

    [TestMethod]
    public void Agents_ReplacesOnlyBlock()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "AGENTS.md");
        Write(path, "# Top\n\n<!-- arv:begin -->\nold text\n<!-- arv:end -->\n\n## After\nkeep\n");
        Assert.AreEqual(InstallAction.Updated, InstallAgents(dir.Path).Action);
        Assert.AreEqual("# Top\n\n" + AgentsBlock + "\n## After\nkeep\n", Read(path));
        Assert.AreEqual(InstallAction.Unchanged, InstallAgents(dir.Path).Action);
    }

    [TestMethod]
    public void Agents_CrlfPreserved()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "AGENTS.md");
        Write(path, "# Top\r\n");
        InstallAgents(dir.Path);
        Assert.AreEqual(("# Top\n\n" + AgentsBlock).Replace("\n", "\r\n", StringComparison.Ordinal), Read(path));
        Assert.AreEqual(InstallAction.Unchanged, InstallAgents(dir.Path).Action);
    }

    [TestMethod]
    public void Agents_BeginWithoutEnd_Throws()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "AGENTS.md");
        Write(path, "<!-- arv:begin -->\nhalf\n");
        Assert.ThrowsExactly<ArvException>(() => InstallAgents(dir.Path));
        Assert.AreEqual("<!-- arv:begin -->\nhalf\n", Read(path));
    }

    [TestMethod]
    public void Gitignore_CreateAppendReplace()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ".gitignore");
        Assert.AreEqual(new InstallResult(".gitignore", InstallAction.Created), InstallGitignore(dir.Path));
        Assert.AreEqual(GitignoreBlock, Read(path));

        Write(path, "bin/\nobj/\n");
        Assert.AreEqual(InstallAction.Updated, InstallGitignore(dir.Path).Action);
        Assert.AreEqual("bin/\nobj/\n\n" + GitignoreBlock, Read(path));
        Assert.AreEqual(InstallAction.Unchanged, InstallGitignore(dir.Path).Action);

        Write(path, "bin/\n# arv:begin\n/.arv/arv.db\n# arv:end\nobj/\n");
        Assert.AreEqual(InstallAction.Updated, InstallGitignore(dir.Path).Action);
        Assert.AreEqual("bin/\n" + GitignoreBlock + "obj/\n", Read(path));
    }

    // ---------------- pre-push ----------------

    private static Git GitFor(TempGitRepo repo) => new(environment: repo.GitEnvironment);

    private static RepoInfo InfoFor(TempGitRepo repo, string root)
    {
        var gitDir = Path.GetFullPath(repo.RunGitIn(root, "rev-parse", "--path-format=absolute", "--git-dir").Trim());
        return new RepoInfo(root, gitDir);
    }

    private static void AssertExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = File.GetUnixFileMode(path);
        Assert.AreEqual(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
            mode & (UnixFileMode)0x1FF);
    }

    [TestMethod]
    public void PrePush_PlainRepo()
    {
        using var repo = new TempGitRepo();
        var result = PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo));
        Assert.AreEqual(new InstallResult(".git/hooks/pre-push", InstallAction.Created), result);
        var path = Path.Combine(repo.Root, ".git", "hooks", "pre-push");
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(PrePush), File.ReadAllBytes(path));
        AssertExecutable(path);

        Assert.AreEqual(InstallAction.Unchanged, PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo)).Action);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(PrePush), File.ReadAllBytes(path));
    }

    [TestMethod]
    public void PrePush_ModeIs0755OnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Unix file modes do not apply on Windows.");
            return;
        }

        using var repo = new TempGitRepo();
        var path = Path.Combine(repo.Root, ".git", "hooks", "pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, PrePush);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        Assert.AreEqual(InstallAction.Updated, PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo)).Action);
        AssertExecutable(path);
    }

    [TestMethod]
    public void PrePush_OutdatedArvHook_IsUpdated()
    {
        using var repo = new TempGitRepo();
        var path = Path.Combine(repo.Root, ".git", "hooks", "pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "#!/bin/sh\r\n# arv:pre-push old\r\nexec arv gate\r\n");
        Assert.AreEqual(InstallAction.Updated, PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo)).Action);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(PrePush), File.ReadAllBytes(path));
    }

    [TestMethod]
    public void PrePush_RelativeCoreHooksPath()
    {
        using var repo = new TempGitRepo();
        repo.RunGit("config", "core.hooksPath", ".husky");
        var result = PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo));
        Assert.AreEqual(new InstallResult(".husky/pre-push", InstallAction.Created), result);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(PrePush), File.ReadAllBytes(Path.Combine(repo.Root, ".husky", "pre-push")));
        Assert.IsFalse(File.Exists(Path.Combine(repo.Root, ".git", "hooks", "pre-push")));
    }

    [TestMethod]
    public void PrePush_AbsoluteCoreHooksPathOutsideRepo_ReportsAbsolutePath()
    {
        using var repo = new TempGitRepo();
        var hooks = Path.Combine(repo.BaseDirectory, "shared hooks");
        repo.RunGit("config", "core.hooksPath", hooks.Replace('\\', '/'));
        var result = PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo));
        var expected = Path.Combine(hooks, "pre-push");
        Assert.AreEqual(new InstallResult(expected, InstallAction.Created), result);
        Assert.IsTrue(File.Exists(expected));
    }

    [TestMethod]
    public void PrePush_LinkedWorktree_UsesCommonHooksDirectory()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        var worktree = Path.Combine(repo.BaseDirectory, "linked wt");
        repo.RunGit("worktree", "add", "--quiet", "-b", "wt", worktree);
        worktree = Path.GetFullPath(repo.RunGitIn(worktree, "rev-parse", "--show-toplevel").Trim());

        var result = PrePushHookFile.Install(InfoFor(repo, worktree), GitFor(repo));
        var common = Path.Combine(repo.Root, ".git", "hooks", "pre-push");
        Assert.AreEqual(new InstallResult(common, InstallAction.Created), result);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(PrePush), File.ReadAllBytes(common));
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".git", "worktrees", "linked wt", "hooks")));

        Assert.AreEqual(InstallAction.Unchanged, PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo)).Action);
    }

    [TestMethod]
    public void PrePush_ForeignHook_ThrowsAndIsUntouched()
    {
        using var repo = new TempGitRepo();
        var path = Path.Combine(repo.Root, ".git", "hooks", "pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string foreign = "#!/bin/sh\nnpm test\n";
        File.WriteAllText(path, foreign);

        var e = Assert.ThrowsExactly<ArvException>(() => PrePushHookFile.Install(InfoFor(repo, repo.Root), GitFor(repo)));
        Assert.AreEqual(
            "'.git/hooks/pre-push' already exists and was not installed by arv; add 'arv gate --pre-push \"$@\"' to it manually.",
            e.Message);
        Assert.AreEqual(foreign, File.ReadAllText(path));
    }

    // ---------------- PathProbe ----------------

    [TestMethod]
    public void PathProbe_FindsFileInPath()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Covered by PathProbe_Windows_UsesPathExt on Windows.");
            return;
        }

        using var dir = new TempDir();
        var bin = Path.Combine(dir.Path, "my bin");
        Directory.CreateDirectory(bin);
        var empty = Path.Combine(dir.Path, "empty");
        Directory.CreateDirectory(empty);

        string? Env(string name) => name == "PATH" ? empty + Path.PathSeparator + bin : null;
        Assert.IsFalse(PathProbe.IsOnPath("arv", Env));

        Directory.CreateDirectory(Path.Combine(empty, "arv"));
        Assert.IsFalse(PathProbe.IsOnPath("arv", Env), "a directory named arv is not an executable");

        File.WriteAllText(Path.Combine(bin, "arv"), string.Empty);
        Assert.IsTrue(PathProbe.IsOnPath("arv", Env));
        Assert.IsFalse(PathProbe.IsOnPath("arv", _ => null));
        Assert.IsFalse(PathProbe.IsOnPath("arv", n => n == "PATH" ? empty : null));
    }

    [TestMethod]
    public void PathProbe_Windows_UsesPathExt()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("PATHEXT applies only on Windows.");
            return;
        }

        using var dir = new TempDir();
        string? Env(string name) => name switch
        {
            "PATH" => dir.Path,
            "PATHEXT" => ".COM;.EXE",
            _ => null,
        };
        Assert.IsFalse(PathProbe.IsOnPath("arv", Env));
        File.WriteAllText(Path.Combine(dir.Path, "arv"), string.Empty);
        Assert.IsFalse(PathProbe.IsOnPath("arv", Env), "an extensionless file is not runnable on Windows");
        File.WriteAllText(Path.Combine(dir.Path, "arv.exe"), string.Empty);
        Assert.IsTrue(PathProbe.IsOnPath("arv", Env));
        Assert.IsTrue(PathProbe.IsOnPath("arv", n => n == "PATH" ? dir.Path : null), "default PATHEXT includes .EXE");
    }
}
