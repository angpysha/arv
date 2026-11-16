using System.Text.Json;
using Arv.Cli.Output;
using Arv.Cli.Tests.TestSupport;
using Arv.Core.Reviews;
using Arv.TestSupport;

namespace Arv.Cli.Tests;

/// <summary>US1: <c>arv submit</c> through the real apphost (contracts/cli.md "arv submit", FR-033…FR-037).</summary>
[TestClass]
public sealed class SubmitCommandTests
{
    private const string Round1Toon =
        "review: r_1\n"
        + "round: 1\n"
        + "files: 1\n"
        + "next: \"Wait for the human verdict, then run arv show r_1.\"\n";

    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>, with one changed file.</summary>
    private static TempGitRepo FeatureRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\n");
        return repo;
    }

    /// <summary>Runs arv with the repo's isolated git config (no user hooksPath, excludes or identity leaks in).</summary>
    private static ProcessResult Arv(TempGitRepo repo, params string[] args) =>
        ArvProcess.RunExecutable(
            ArvProcess.ApphostPath,
            repo.Root,
            args,
            repo.GitEnvironment.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal),
            ArvProcess.DefaultTimeout);

    private static string Lf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static void AssertError(ProcessResult result, string expectedStderr)
    {
        Assert.AreEqual(1, result.ExitCode, result.Stderr);
        Assert.AreEqual(expectedStderr + "\n", Lf(result.Stderr));
        Assert.AreEqual(string.Empty, result.Stdout);
    }

    // ---- stdout --------------------------------------------------------------------------

    [TestMethod]
    public void Submit_NewRound_PrintsToon()
    {
        using var repo = FeatureRepo();

        var result = Arv(repo, "submit", "-m", "first round");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(string.Empty, result.Stderr);
        Assert.AreEqual(Round1Toon, result.Stdout);
    }

    [TestMethod]
    public void Submit_Unchanged_PrintsToonWithUnchanged()
    {
        using var repo = FeatureRepo();
        Assert.AreEqual(0, Arv(repo, "submit", "-m", "first round").ExitCode);

        var result = Arv(repo, "submit", "--message=another summary");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "review: r_1\n"
            + "round: 1\n"
            + "files: 1\n"
            + "unchanged: true\n"
            + "next: No changes since round 1. Edit files before submitting again.\n",
            result.Stdout);
    }

    [TestMethod]
    public void Submit_SecondRound_ExplicitToonFormat_AndTargetEqualsForm()
    {
        using var repo = FeatureRepo();
        Assert.AreEqual(0, Arv(repo, "submit", "-m", "first", "--target", "main").ExitCode);
        repo.WriteFile("b.txt", "b\n");

        var result = Arv(repo, "--format", "toon", "submit", "--message", "second", "--target=main");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(
            "review: r_1\nround: 2\nfiles: 2\nnext: \"Wait for the human verdict, then run arv show r_1.\"\n",
            result.Stdout);
    }

    [TestMethod]
    public void Submit_FormatJson_PrintsOneObjectWithContractKeysAndTypes()
    {
        using var repo = FeatureRepo();

        var first = Arv(repo, "--format", "json", "submit", "-m", "Перший раунд 🚀");
        var again = Arv(repo, "--format=json", "submit", "-m", "again");

        Assert.AreEqual(0, first.ExitCode, first.Stderr);
        Assert.AreEqual(
            "{\"review\":\"r_1\",\"round\":1,\"files\":1,\"unchanged\":false,\"next\":\"Wait for the human verdict, then run arv show r_1.\"}\n",
            first.Stdout);

        Assert.AreEqual(0, again.ExitCode, again.Stderr);
        Assert.IsTrue(again.Stdout.EndsWith("}\n", StringComparison.Ordinal));
        Assert.AreEqual(1, again.Stdout.Count(c => c == '\n'));
        using var doc = JsonDocument.Parse(again.Stdout);
        var root = doc.RootElement;
        CollectionAssert.AreEqual(
            new[] { "review", "round", "files", "unchanged", "next" },
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.AreEqual(JsonValueKind.String, root.GetProperty("review").ValueKind);
        Assert.AreEqual(1, root.GetProperty("round").GetInt32());
        Assert.AreEqual(1, root.GetProperty("files").GetInt32());
        Assert.AreEqual(JsonValueKind.True, root.GetProperty("unchanged").ValueKind);
        Assert.AreEqual("No changes since round 1. Edit files before submitting again.", root.GetProperty("next").GetString());
    }

    [TestMethod]
    public void JsonOutput_WritesNonAsciiAsIs_OnOneLine()
    {
        var json = JsonOutput.Render(w =>
        {
            w.WriteString("summary", "Привіт, \"світ\" 🚀\n<b>");
            w.WriteNumber("n", 3);
        });

        Assert.AreEqual("{\"summary\":\"Привіт, \\\"світ\\\" 🚀\\n<b>\",\"n\":3}\n", json);
    }

    [TestMethod]
    public void JsonOutput_LiteralBackslashU_IsNotUnescaped()
    {
        var json = JsonOutput.Render(w => w.WriteString("s", "\\uD83D\\uDE80 \\\U0001F680"));

        Assert.AreEqual("{\"s\":\"\\\\uD83D\\\\uDE80 \\\\\U0001F680\"}\n", json);
        using var doc = JsonDocument.Parse(json);
        Assert.AreEqual("\\uD83D\\uDE80 \\\U0001F680", doc.RootElement.GetProperty("s").GetString());
    }

    [TestMethod]
    public void SubmitOutput_Human_MatchesContract()
    {
        var round2 = new SubmitResult(new ReviewId(12), 2, 3, Unchanged: false, CreatedReview: false);
        var one = new SubmitResult(new ReviewId(12), 1, 1, Unchanged: false, CreatedReview: true);
        var unchanged = new SubmitResult(new ReviewId(12), 2, 3, Unchanged: true, CreatedReview: false);

        Assert.AreEqual(
            "Submitted r_12 round 2: 3 files changed against main.\nNext: Wait for the human verdict, then run arv show r_12.\n",
            SubmitOutput.Human(round2, "main"));
        Assert.AreEqual(
            "Submitted r_12 round 1: 1 file changed against develop.\nNext: Wait for the human verdict, then run arv show r_12.\n",
            SubmitOutput.Human(one, "develop"));
        Assert.AreEqual(
            "No changes since round 2 of r_12.\nNext: No changes since round 2. Edit files before submitting again.\n",
            SubmitOutput.Human(unchanged, "main"));
    }

    [TestMethod]
    public void Help_ListsSubmit()
    {
        using var dir = new TempDir();

        var result = ArvProcess.Run(dir.Path, "--help");

        Assert.AreEqual(0, result.ExitCode);
        StringAssert.Contains(result.Stdout, "  submit");
    }

    [TestMethod]
    public void SubmitHelp_PrintsUsage_WithoutTouchingTheRepository()
    {
        using var repo = FeatureRepo();

        var result = Arv(repo, "submit", "--help");

        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        StringAssert.StartsWith(result.Stdout, "Usage: arv submit -m <summary> [--target <branch>]\n");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    // ---- errors (contracts/cli.md "Коди і помилки") ----------------------------------------

    [TestMethod]
    public void Submit_WithoutMessage_Fails()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "submit"), "arv: option '--message' is required.");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    public void Submit_ErrorWithFormatJson_IsTextOnStderr_StdoutEmpty()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "--format", "json", "submit"), "arv: option '--message' is required.");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    public void Submit_EmptyMessage_Fails(string message)
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "submit", "-m", message), "arv: summary must not be empty.");
    }

    [TestMethod]
    public void Submit_BothShortAndLongMessage_Fails()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "submit", "-m", "a", "--message", "b"), "arv: option '--message' specified more than once.");
    }

    [TestMethod]
    [DataRow("--paths", "src/**")]
    [DataRow("--paths=src/**", null)]
    [DataRow("--paths", null)]
    public void Submit_Paths_IsNotSupported(string paths, string? value)
    {
        using var repo = FeatureRepo();
        string[] args = value is null ? ["submit", "-m", "s", paths] : ["submit", "-m", "s", paths, value];

        AssertError(Arv(repo, args), "arv: --paths is not supported yet; path filters arrive with artifact review.");
        Assert.IsFalse(Directory.Exists(Path.Combine(repo.Root, ".arv")));
    }

    [TestMethod]
    public void Submit_NoCommits_Fails()
    {
        using var repo = new TempGitRepo();
        repo.WriteFile("a.txt", "one\n");

        AssertError(Arv(repo, "submit", "-m", "s"), "arv: repository has no commits; create an initial commit first.");
    }

    [TestMethod]
    public void Submit_DetachedHead_Fails()
    {
        using var repo = FeatureRepo();
        repo.RunGit("switch", "--quiet", "--detach", "HEAD");

        AssertError(Arv(repo, "submit", "-m", "s"), "arv: HEAD is detached; switch to a branch first.");
    }

    [TestMethod]
    public void Submit_TargetNotFound_Fails()
    {
        using var repo = FeatureRepo();

        AssertError(
            Arv(repo, "submit", "-m", "s", "--target", "develop"),
            "arv: target branch 'develop' not found (looked for refs/heads/develop and refs/remotes/origin/develop); pass --target.");
    }

    [TestMethod]
    public void Submit_NoCommonAncestor_Fails()
    {
        using var repo = new TempGitRepo(withInitialCommit: true);
        repo.RunGit("switch", "--quiet", "--orphan", "other");
        repo.WriteFile("other.txt", "other\n");
        repo.Commit("unrelated");

        AssertError(Arv(repo, "submit", "-m", "s"), "arv: branch 'other' has no common ancestor with 'main'.");
    }

    [TestMethod]
    public void Submit_OtherTargetThanReview_Fails()
    {
        using var repo = FeatureRepo();
        repo.RunGit("branch", "develop", "main");
        Assert.AreEqual(0, Arv(repo, "submit", "-m", "first").ExitCode);
        repo.WriteFile("a.txt", "two\n");

        AssertError(
            Arv(repo, "submit", "-m", "second", "--target", "develop"),
            "arv: review r_1 targets 'main'; close it to change the target to 'develop'.");
    }

    [TestMethod]
    public void Submit_SnapshotFails_ReportsGitError()
    {
        using var repo = FeatureRepo();
        var nested = repo.CreateDirectory("nested");
        repo.RunGitIn(nested, "init", "--quiet");
        repo.WriteFile("nested/file.txt", "x\n");

        var result = Arv(repo, "submit", "-m", "s");

        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(string.Empty, result.Stdout);
        StringAssert.StartsWith(Lf(result.Stderr), "arv: cannot snapshot the work tree: ");
        Assert.AreEqual(1, Lf(result.Stderr).Count(c => c == '\n'), result.Stderr);
    }

    [TestMethod]
    public void Submit_RefWriteFails_ReportsRef()
    {
        using var repo = FeatureRepo();
        var hook = Path.Combine(repo.Root, ".git", "hooks", "reference-transaction");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(
            hook,
            "#!/bin/sh\n"
            + "[ \"$1\" = prepared ] || exit 0\n"
            + "while read -r old new ref; do\n"
            + "  case \"$ref\" in refs/arv/*) echo \"fatal: blocked by test hook\" >&2; exit 1;; esac\n"
            + "done\n"
            + "exit 0\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var result = Arv(repo, "submit", "-m", "s");

        if (result.ExitCode == 0 && OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("the reference-transaction hook did not run on this machine.");
        }

        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(string.Empty, result.Stdout);
        StringAssert.StartsWith(Lf(result.Stderr), "arv: cannot write snapshot ref 'refs/arv/");
        StringAssert.Contains(Lf(result.Stderr), "/r_1/1': ");
    }

    [TestMethod]
    public void Submit_UnexpectedArgument_Fails()
    {
        using var repo = FeatureRepo();

        AssertError(Arv(repo, "submit", "-m", "s", "extra"), "arv: unexpected argument 'extra' for 'submit'. Run 'arv submit --help'.");
    }
}
