using System.Text.Json;
using System.Text.Json.Nodes;
using Arv.Cli.Cli;
using Arv.Cli.Commands;
using Arv.Cli.Init;
using Arv.Cli.Output;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>
/// T012 / US3: <c>arv init</c> in-process (contracts/cli.md "arv init", FR-026…FR-031, SC-005).
/// The dispatcher's git runner inherits the process environment, so every run sets
/// <c>GIT_CONFIG_GLOBAL</c>/<c>GIT_CONFIG_NOSYSTEM</c> to the repo's isolated config for its
/// duration (a user <c>core.hooksPath</c> must never redirect the pre-push hook out of the temp
/// repo); hence <see cref="DoNotParallelizeAttribute"/>. <c>PATH</c> is controlled only through
/// <see cref="InitCommand"/>'s environment seam.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class InitCommandTests
{
    private static readonly string ArvFileName = OperatingSystem.IsWindows() ? "arv.exe" : "arv";

    private static readonly string[] AllFiles =
        [".arv/", ".gitignore", ".claude/settings.json", ".github/hooks/arv.json", "AGENTS.md", ".git/hooks/pre-push"];

    // ---- harness ---------------------------------------------------------------------------

    private static Func<string, string?> PathEnv(string? path) =>
        name => string.Equals(name, "PATH", StringComparison.Ordinal) ? path : null;

    /// <summary>A PATH with one directory that contains no arv.</summary>
    private static Func<string, string?> NoArv(TempGitRepo repo)
    {
        var dir = Path.Combine(repo.BaseDirectory, "empty bin");
        Directory.CreateDirectory(dir);
        return PathEnv(dir);
    }

    private static (int Code, string Out, string Err) Run(
        TempGitRepo repo,
        string workingDirectory,
        Func<string, string?> environment,
        IReadOnlyDictionary<string, string?>? extraProcessEnv,
        bool redirected,
        params string[] args)
    {
        var processEnv = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = repo.GitEnvironment["GIT_CONFIG_GLOBAL"],
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        };
        if (extraProcessEnv is not null)
        {
            foreach (var pair in extraProcessEnv)
            {
                processEnv[pair.Key] = pair.Value;
            }
        }

        var saved = processEnv.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
        try
        {
            foreach (var pair in processEnv)
            {
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            }

            var @out = new StringWriter();
            var err = new StringWriter();
            var code = Dispatcher.Run(
                args,
                [new InitCommand(environment)],
                new ConsoleIo(@out, err, workingDirectory, _ => null, stdoutIsRedirected: redirected));
            return (code, @out.ToString(), err.ToString());
        }
        finally
        {
            foreach (var pair in saved)
            {
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            }
        }
    }

    private static (int Code, string Out, string Err) Toon(TempGitRepo repo, Func<string, string?> environment, params string[] args) =>
        Run(repo, repo.Root, environment, null, redirected: true, args);

    private static string Lf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string ExpectedToon(IReadOnlyList<string> files, string action, bool warning)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("init: ok\n");
        sb.Append("files[").Append(files.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("]{file,action}:\n");
        foreach (var file in files)
        {
            sb.Append("  ").Append(file).Append(',').Append(action).Append('\n');
        }

        sb.Append(warning
            ? "warnings[1]{message}:\n  arv is not on PATH; agent hooks call arv from PATH and will not block without it.\n"
            : "warnings: []\n");
        sb.Append("next: \"Restart agent sessions and trust this folder in Copilot (it loads repository hooks only in trusted folders), then run arv submit -m <summary>.\"\n");
        return sb.ToString();
    }

    private static Dictionary<string, byte[]> ReadAll(TempGitRepo repo, IEnumerable<string> files) =>
        files.Where(f => !f.EndsWith('/'))
            .ToDictionary(f => f, f => File.ReadAllBytes(repo.PathOf(f)), StringComparer.Ordinal);

    private static void AssertCanonicalFiles(TempGitRepo repo)
    {
        Assert.IsTrue(File.Exists(repo.PathOf(".arv/arv.db")));
        Assert.AreEqual(
            HookTemplates.GitignoreBeginMarker + "\n" + HookTemplates.GitignoreBlockBody + HookTemplates.GitignoreEndMarker + "\n",
            File.ReadAllText(repo.PathOf(".gitignore")));
        Assert.AreEqual(
            HookTemplates.AgentsBeginMarker + "\n" + HookTemplates.AgentsBlockBody + HookTemplates.AgentsEndMarker + "\n",
            File.ReadAllText(repo.PathOf("AGENTS.md")));
        Assert.AreEqual(HookTemplates.CopilotHooksJson("\n"), File.ReadAllText(repo.PathOf(".github/hooks/arv.json")));

        var settingsText = File.ReadAllText(repo.PathOf(".claude/settings.json"));
        Assert.IsFalse(settingsText.Contains('\r', StringComparison.Ordinal));
        Assert.IsTrue(settingsText.EndsWith("}\n", StringComparison.Ordinal));
        var expected = new JsonObject
        {
            ["hooks"] = new JsonObject { ["PreToolUse"] = new JsonArray(JsonNode.Parse(HookTemplates.ClaudeEntryJson)) },
        };
        Assert.IsTrue(JsonNode.DeepEquals(expected, JsonNode.Parse(settingsText)), settingsText);
    }

    // ---- happy path ------------------------------------------------------------------------

    [TestMethod]
    public void FreshRepo_CreatesEveryFile_WithCanonicalContent()
    {
        using var repo = new TempGitRepo();

        var (code, @out, err) = Toon(repo, NoArv(repo), "init", "--git-hook");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(string.Empty, err);
        Assert.AreEqual(ExpectedToon(AllFiles, "created", warning: true), @out);
        AssertCanonicalFiles(repo);
        Assert.AreEqual(HookTemplates.PrePushScript, File.ReadAllText(repo.PathOf(".git/hooks/pre-push")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.AreEqual((UnixFileMode)0x1ED, File.GetUnixFileMode(repo.PathOf(".git/hooks/pre-push")) & (UnixFileMode)0x1FF);
        }
    }

    [TestMethod]
    public void WithoutGitHook_DoesNotInstallPrePush()
    {
        using var repo = new TempGitRepo();

        var (code, @out, err) = Toon(repo, NoArv(repo), "init");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(ExpectedToon(AllFiles[..^1], "created", warning: true), @out);
        Assert.IsFalse(File.Exists(repo.PathOf(".git/hooks/pre-push")));
    }

    [TestMethod]
    public void SecondRun_ReportsAllUnchanged_AndFilesAreByteIdentical()
    {
        using var repo = new TempGitRepo();
        var env = NoArv(repo);
        Assert.AreEqual(0, Toon(repo, env, "init", "--git-hook").Code);
        var before = ReadAll(repo, AllFiles);
        var modeBefore = OperatingSystem.IsWindows() ? default : File.GetUnixFileMode(repo.PathOf(".git/hooks/pre-push"));

        var (code, @out, err) = Toon(repo, env, "init", "--git-hook");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(ExpectedToon(AllFiles, "unchanged", warning: true), @out);
        var after = ReadAll(repo, AllFiles);
        foreach (var pair in before)
        {
            CollectionAssert.AreEqual(pair.Value, after[pair.Key], pair.Key);
        }

        if (!OperatingSystem.IsWindows())
        {
            Assert.AreEqual(modeBefore, File.GetUnixFileMode(repo.PathOf(".git/hooks/pre-push")));
        }
    }

    [TestMethod]
    public void ExistingGitignore_IsUpdated_AndOtherFilesCreated()
    {
        using var repo = new TempGitRepo();
        repo.WriteFile(".gitignore", "bin/\n");

        var (code, @out, err) = Toon(repo, NoArv(repo), "init");

        Assert.AreEqual(0, code, err);
        StringAssert.Contains(@out, "  .gitignore,updated\n");
        StringAssert.Contains(@out, "  .arv/,created\n");
        Assert.AreEqual(
            "bin/\n\n" + HookTemplates.GitignoreBeginMarker + "\n" + HookTemplates.GitignoreBlockBody + HookTemplates.GitignoreEndMarker + "\n",
            File.ReadAllText(repo.PathOf(".gitignore")));
    }

    [TestMethod]
    public void FromSubdirectory_InstallsAtWorkTreeRoot()
    {
        using var repo = new TempGitRepo();
        var sub = repo.CreateDirectory(Path.Combine("src", "deep dir"));

        var (code, @out, err) = Run(repo, sub, NoArv(repo), null, redirected: true, "init", "--git-hook");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(ExpectedToon(AllFiles, "created", warning: true), @out);
        AssertCanonicalFiles(repo);
        Assert.IsFalse(Directory.Exists(Path.Combine(sub, ".arv")));
        Assert.IsFalse(File.Exists(Path.Combine(sub, "AGENTS.md")));
        Assert.IsFalse(Directory.Exists(Path.Combine(sub, ".claude")));
    }

    // ---- PATH warning ----------------------------------------------------------------------

    [TestMethod]
    public void ArvOnPath_NoWarning()
    {
        using var repo = new TempGitRepo();
        var bin = Path.Combine(repo.BaseDirectory, "bin with space");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, ArvFileName), "stub");
        var env = PathEnv(Path.Combine(repo.BaseDirectory, "empty") + Path.PathSeparator + bin);

        var (code, @out, err) = Toon(repo, env, "init");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(ExpectedToon(AllFiles[..^1], "created", warning: false), @out);
    }

    [TestMethod]
    public void NoPath_Warns()
    {
        using var repo = new TempGitRepo();

        var (code, @out, err) = Toon(repo, PathEnv(null), "init");

        Assert.AreEqual(0, code, err);
        StringAssert.Contains(@out, "warnings[1]{message}:\n  arv is not on PATH; agent hooks call arv from PATH and will not block without it.\n");
    }

    // ---- formats ---------------------------------------------------------------------------

    [TestMethod]
    public void JsonFormat_HasContractKeys()
    {
        using var repo = new TempGitRepo();

        var (code, @out, err) = Toon(repo, NoArv(repo), "--format", "json", "init", "--git-hook");

        Assert.AreEqual(0, code, err);
        Assert.IsTrue(@out.EndsWith("}\n", StringComparison.Ordinal));
        Assert.AreEqual(1, @out.Count(c => c == '\n'));
        using var doc = JsonDocument.Parse(@out);
        var root = doc.RootElement;
        CollectionAssert.AreEqual(
            new[] { "init", "files", "warnings", "next" },
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual("ok", root.GetProperty("init").GetString());
        var files = root.GetProperty("files").EnumerateArray().ToArray();
        CollectionAssert.AreEqual(AllFiles, files.Select(f => f.GetProperty("file").GetString()).ToArray());
        Assert.IsTrue(files.All(f => f.GetProperty("action").GetString() == "created"));
        CollectionAssert.AreEqual(
            new[] { InitOutput.NotOnPathWarning },
            root.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).ToArray());
        Assert.AreEqual(InitOutput.Next, root.GetProperty("next").GetString());
    }

    [TestMethod]
    public void HumanFormat_OneLinePerFile_ThenWarningAndNext()
    {
        using var repo = new TempGitRepo();

        var (code, @out, err) = Run(repo, repo.Root, NoArv(repo), null, redirected: false, "init");

        Assert.AreEqual(0, code, err);
        Assert.AreEqual(
            "created   .arv/\n"
            + "created   .gitignore\n"
            + "created   .claude/settings.json\n"
            + "created   .github/hooks/arv.json\n"
            + "created   AGENTS.md\n"
            + "Warning: arv is not on PATH; agent hooks call arv from PATH and will not block without it.\n"
            + "Next: Restart agent sessions and trust this folder in Copilot (it loads repository hooks only in trusted folders), then run arv submit -m <summary>.\n",
            @out);

        var second = Run(repo, repo.Root, NoArv(repo), null, redirected: false, "init");
        StringAssert.StartsWith(second.Out, "unchanged .arv/\n");
    }

    // ---- errors ----------------------------------------------------------------------------

    [TestMethod]
    public void ForeignPrePush_FailsWithContractMessage_AndIsUntouched()
    {
        using var repo = new TempGitRepo();
        var hook = repo.PathOf(".git/hooks/pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\necho mine\n");
        var before = File.ReadAllBytes(hook);

        var (code, @out, err) = Toon(repo, NoArv(repo), "init", "--git-hook");

        Assert.AreEqual(1, code);
        Assert.AreEqual(string.Empty, @out);
        Assert.AreEqual(
            "arv: '.git/hooks/pre-push' already exists and was not installed by arv; add 'arv gate --pre-push \"$@\"' to it manually.\n",
            Lf(err));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(hook));
        // Files before the failing one are written; a rerun without --git-hook is clean.
        Assert.IsTrue(File.Exists(repo.PathOf("AGENTS.md")));
    }

    [TestMethod]
    public void ManuallyIntegratedPrePush_IsLeftAlone_AndReportedUnchanged()
    {
        using var repo = new TempGitRepo();
        var hook = repo.PathOf(".git/hooks/pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "#!/bin/sh\nmy-checks || exit 1\narv gate --pre-push \"$@\"\n");
        var before = File.ReadAllBytes(hook);
        var modeBefore = OperatingSystem.IsWindows() ? default : File.GetUnixFileMode(hook);

        var (code, @out, err) = Toon(repo, NoArv(repo), "init", "--git-hook");

        Assert.AreEqual(0, code, err);
        StringAssert.Contains(@out, "  .git/hooks/pre-push,unchanged\n");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(hook));
        if (!OperatingSystem.IsWindows())
        {
            Assert.AreEqual(modeBefore, File.GetUnixFileMode(hook));
        }
    }

    [TestMethod]
    public void InvalidClaudeSettings_Fails_FileUnchanged_LaterFilesNotWritten()
    {
        using var repo = new TempGitRepo();
        var settings = repo.WriteFile(".claude/settings.json", "{ \"hooks\": ");
        var before = File.ReadAllBytes(settings);

        var (code, @out, err) = Toon(repo, NoArv(repo), "init");

        Assert.AreEqual(1, code);
        Assert.AreEqual(string.Empty, @out);
        var text = Lf(err);
        StringAssert.StartsWith(text, "arv: cannot update '.claude/settings.json': invalid JSON (");
        StringAssert.EndsWith(text, "); fix it and run arv init again.\n");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(settings));
        Assert.IsTrue(File.Exists(repo.PathOf(".gitignore")));
        Assert.IsFalse(File.Exists(repo.PathOf(".github/hooks/arv.json")));
        Assert.IsFalse(File.Exists(repo.PathOf("AGENTS.md")));
    }

    [TestMethod]
    public void OutsideGitRepository_FailsWithContractMessage()
    {
        using var dir = new TempDir();
        using var repo = new TempGitRepo(); // only for its isolated git config

        var (code, @out, err) = Run(repo, dir.Path, PathEnv(null), null, redirected: true, "init");

        Assert.AreEqual(1, code);
        Assert.AreEqual(string.Empty, @out);
        Assert.AreEqual("arv: not inside a git work tree.\n", Lf(err));
        Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(dir.Path).Count());
    }

    [TestMethod]
    public void UnexpectedArgument_Fails()
    {
        using var repo = new TempGitRepo();

        var (code, _, err) = Toon(repo, PathEnv(null), "init", "extra");

        Assert.AreEqual(1, code);
        Assert.AreEqual("arv: unexpected argument 'extra' for 'init'. Run 'arv init --help'.\n", Lf(err));
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")));
    }

    [TestMethod]
    public void Help_PrintsUsage_WithoutRepository()
    {
        using var dir = new TempDir();
        using var repo = new TempGitRepo();

        var (code, @out, err) = Run(repo, dir.Path, PathEnv(null), null, redirected: true, "init", "--help");

        Assert.AreEqual(0, code, err);
        StringAssert.StartsWith(@out, "Usage: arv init [--git-hook]\n");
        Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(dir.Path).Count());
    }

    // ---- SC-005 ----------------------------------------------------------------------------

    [TestMethod]
    public void Init_DoesNotTouchHome_OrGlobalGitConfig()
    {
        using var repo = new TempGitRepo();
        using var home = new TempDir();
        var globalConfig = repo.GitEnvironment["GIT_CONFIG_GLOBAL"];
        var configBefore = File.ReadAllBytes(globalConfig);
        var processEnv = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["HOME"] = home.Path,
            ["USERPROFILE"] = home.Path,
            ["XDG_CONFIG_HOME"] = home.Path,
        };

        var first = Run(repo, repo.Root, NoArv(repo), processEnv, redirected: true, "init", "--git-hook");
        var second = Run(repo, repo.Root, NoArv(repo), processEnv, redirected: true, "init", "--git-hook");

        Assert.AreEqual(0, first.Code, first.Err);
        Assert.AreEqual(0, second.Code, second.Err);
        Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(home.Path).Count());
        CollectionAssert.AreEqual(configBefore, File.ReadAllBytes(globalConfig));
    }
}
