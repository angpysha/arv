using Arv.Core.Reviews;
using Arv.Core.Snapshots;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;
using Microsoft.Data.Sqlite;

namespace Arv.Core.Tests;

/// <summary>US1: <see cref="ReviewService.Submit"/> (FR-006…FR-015, research R-CONC-1, SC-001, SC-004).</summary>
[TestClass]
public sealed class ReviewServiceSubmitTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 1, 2, 3, 4, 5, 678, TimeSpan.Zero);

    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>, plus an opened store.</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture(bool switchToFeature = true, Action<TempGitRepo>? beforeStore = null)
        {
            Repo = new TempGitRepo(withInitialCommit: true);
            beforeStore?.Invoke(Repo);
            if (switchToFeature)
            {
                Repo.SwitchNewBranch("feature");
            }

            Git = new Git(environment: Repo.GitEnvironment);
            Info = RepoLocator.Locate(Repo.Root, Git);
            Store = ArvStore.Open(Info);
            Service = new ReviewService(Info, Store, Git, new FixedTime());
        }

        public TempGitRepo Repo { get; }

        public Git Git { get; }

        public RepoInfo Info { get; }

        public ArvStore Store { get; }

        public ReviewService Service { get; }

        public SqliteConnection Db() => Sql.OpenRaw(Store.DatabasePath);

        public string RoundRef(long review, int round) => ArvRefs.RoundRef(Store.StoreKey, new ReviewId(review), round);

        public string? ReadRef(string refName) => ArvRefs.TryRead(Info, Git, refName);

        public string Rev(string revision) => Repo.RunGit("rev-parse", revision).Trim();

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => FixedNow;
    }

    private static long Count(Fixture f, string table)
    {
        using var db = f.Db();
        return Sql.Long(db, "SELECT count(*) FROM " + table);
    }

    private static string Text(Fixture f, string sql)
    {
        using var db = f.Db();
        return (string)Sql.Scalar(db, sql)!;
    }

    [TestMethod]
    public void Submit_First_CreatesOpenCodeReviewWithRoundOneAndRef()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("README.md", "# changed\n");
        f.Repo.WriteFile("src/new.txt", "new\n");
        var head = f.Rev("HEAD");
        var mainSha = f.Rev("main");

        var result = f.Service.Submit("  first round  ", null);

        Assert.AreEqual(new SubmitResult(new ReviewId(1), 1, 2, false, true), result);
        using var db = f.Db();
        Assert.AreEqual("feature|main|code|open|2026-01-02T03:04:05.678Z", Sql.Strings(db,
            "SELECT branch || '|' || target_branch || '|' || kind || '|' || status || '|' || created_at FROM review")[0]);
        Assert.AreEqual(DBNull.Value, Sql.Scalar(db, "SELECT feature FROM review"));

        var tree = (string)Sql.Scalar(db, "SELECT tree_hash FROM round")!;
        Assert.AreEqual(
            $"1|1|{mainSha}|{head}|first round|pending|2026-01-02T03:04:05.678Z",
            Sql.Strings(db, "SELECT review_id || '|' || number || '|' || base_sha || '|' || head_sha || '|' || summary || '|' || verdict || '|' || created_at FROM round")[0]);
        Assert.AreEqual(DBNull.Value, Sql.Scalar(db, "SELECT verdict_note FROM round"));

        var snapshot = f.ReadRef(f.RoundRef(1, 1));
        Assert.IsNotNull(snapshot);
        Assert.AreEqual(tree, f.Rev(snapshot + "^{tree}"));
        Assert.AreEqual(head, f.Rev(snapshot + "^1"));
        Assert.AreEqual("first round", f.Repo.RunGit("log", "-1", "--format=%s", snapshot).Trim());
        Assert.AreEqual("# changed\n", f.Repo.RunGit("cat-file", "blob", snapshot + ":README.md"));
        Assert.AreEqual("new\n", f.Repo.RunGit("cat-file", "blob", snapshot + ":src/new.txt"));
    }

    [TestMethod]
    public void Submit_Twice_AddsRoundTwoToSameReview_WithOwnRefs()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var first = f.Service.Submit("round 1", null);
        f.Repo.WriteFile("a.txt", "two\n");

        var second = f.Service.Submit("round 2", null);

        Assert.AreEqual(new SubmitResult(new ReviewId(1), 2, 1, false, false), second);
        Assert.AreEqual(first.Review, second.Review);
        Assert.AreEqual(1, Count(f, "review"));
        Assert.AreEqual(2, Count(f, "round"));
        var ref1 = f.ReadRef(f.RoundRef(1, 1))!;
        var ref2 = f.ReadRef(f.RoundRef(1, 2))!;
        Assert.AreEqual("one\n", f.Repo.RunGit("cat-file", "blob", ref1 + ":a.txt"));
        Assert.AreEqual("two\n", f.Repo.RunGit("cat-file", "blob", ref2 + ":a.txt"));
        Assert.AreEqual(f.Rev(ref2 + "^{tree}"), Text(f, "SELECT tree_hash FROM round WHERE number = 2"));
    }

    [TestMethod]
    public void Submit_Unchanged_DoesNotCreateRound_EvenWithAnotherSummary()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        var refBefore = f.ReadRef(f.RoundRef(1, 1));

        var again = f.Service.Submit("a different summary", null);

        Assert.AreEqual(new SubmitResult(new ReviewId(1), 1, 1, true, false), again);
        Assert.AreEqual(1, Count(f, "round"));
        Assert.AreEqual("round 1", Text(f, "SELECT summary FROM round"));
        Assert.AreEqual(refBefore, f.ReadRef(f.RoundRef(1, 1)));
        Assert.IsNull(f.ReadRef(f.RoundRef(1, 2)));
    }

    [TestMethod]
    public void Submit_SameTreeButNewBase_CreatesRound()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);

        // main moves and the branch rebases onto it with the same final content
        f.Repo.RunGit("switch", "--quiet", "main");
        f.Repo.WriteFile("b.txt", "b\n");
        f.Repo.Commit("main moves");
        f.Repo.RunGit("switch", "--quiet", "feature");
        f.Repo.RunGit("merge", "--quiet", "--no-edit", "main");
        File.Delete(f.Repo.PathOf("b.txt"));

        var result = f.Service.Submit("round 2", null);

        Assert.IsFalse(result.Unchanged);
        Assert.AreEqual(2, result.Round);
    }

    [TestMethod]
    public void Submit_OtherTarget_ThrowsConflict()
    {
        using var f = new Fixture();
        f.Repo.RunGit("branch", "develop", "main");
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        f.Repo.WriteFile("a.txt", "two\n");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.Submit("round 2", "develop"));

        Assert.AreEqual(ReviewErrorKind.Conflict, ex.Kind);
        Assert.AreEqual("review r_1 targets 'main'; close it to change the target to 'develop'.", ex.Message);
        Assert.AreEqual(1, Count(f, "round"));
    }

    [TestMethod]
    public void Submit_SameExplicitTarget_IsAccepted()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", "main");
        f.Repo.WriteFile("a.txt", "two\n");

        Assert.AreEqual(2, f.Service.Submit("round 2", "main").Round);
    }

    [TestMethod]
    public void Submit_WithoutTarget_UsesStoredTarget()
    {
        using var f = new Fixture(switchToFeature: false);
        f.Repo.SwitchNewBranch("develop");
        f.Repo.WriteFile("dev.txt", "dev\n");
        var developSha = f.Repo.Commit("develop work");
        f.Repo.SwitchNewBranch("feature");
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", "develop");
        f.Repo.WriteFile("a.txt", "two\n");

        var second = f.Service.Submit("round 2", null);

        Assert.AreEqual(2, second.Round);
        Assert.AreEqual(1, second.FilesChanged);
        Assert.AreEqual("develop", Text(f, "SELECT target_branch FROM review"));
        Assert.AreEqual(developSha, Text(f, "SELECT base_sha FROM round WHERE number = 2"));
    }

    [TestMethod]
    public void Submit_TargetOnlyAsOriginRemote_ResolvesAndStoresName()
    {
        using var f = new Fixture();
        var mainSha = f.Rev("main");
        f.Repo.RunGit("update-ref", "refs/remotes/origin/main", mainSha);
        f.Repo.RunGit("branch", "-D", "main");
        f.Repo.WriteFile("a.txt", "one\n");

        var result = f.Service.Submit("round 1", null);

        Assert.AreEqual(1, result.Round);
        Assert.AreEqual("main", Text(f, "SELECT target_branch FROM review"));
        Assert.AreEqual(mainSha, Text(f, "SELECT base_sha FROM round"));
    }

    [TestMethod]
    public void Submit_AfterApproved_AddsRoundAndReopens_KeepingOldVerdict()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        using (var db = f.Db())
        {
            Sql.Exec(db, "UPDATE round SET verdict = 'approved', verdict_note = 'ok' WHERE number = 1; UPDATE review SET status = 'approved'");
        }

        f.Repo.WriteFile("a.txt", "two\n");

        var result = f.Service.Submit("round 2", null);

        Assert.AreEqual(new SubmitResult(new ReviewId(1), 2, 1, false, false), result);
        Assert.AreEqual("open", Text(f, "SELECT status FROM review"));
        Assert.AreEqual("approved|ok", Text(f, "SELECT verdict || '|' || verdict_note FROM round WHERE number = 1"));
        Assert.AreEqual("pending", Text(f, "SELECT verdict FROM round WHERE number = 2"));
    }

    [TestMethod]
    public void Submit_ApprovedAndUnchanged_StaysApproved()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        using (var db = f.Db())
        {
            Sql.Exec(db, "UPDATE round SET verdict = 'approved'; UPDATE review SET status = 'approved'");
        }

        var result = f.Service.Submit("again", null);

        Assert.IsTrue(result.Unchanged);
        Assert.AreEqual(1, result.Round);
        Assert.AreEqual("approved", Text(f, "SELECT status FROM review"));
    }

    [TestMethod]
    public void Submit_AllReviewsClosed_CreatesNewReview()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        using (var db = f.Db())
        {
            Sql.Exec(db, "UPDATE review SET status = 'closed'");
        }

        var result = f.Service.Submit("fresh start", null);

        Assert.AreEqual(new SubmitResult(new ReviewId(2), 1, 1, false, true), result);
        Assert.AreEqual(2, Count(f, "review"));
        Assert.AreEqual("open", Text(f, "SELECT status FROM review WHERE id = 2"));
        Assert.IsNotNull(f.ReadRef(f.RoundRef(2, 1)));
    }

    [TestMethod]
    public void Submit_ClosedReviewWithOtherTarget_NewReviewTakesExplicitTarget()
    {
        using var f = new Fixture();
        f.Repo.RunGit("branch", "develop", "main");
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        using (var db = f.Db())
        {
            Sql.Exec(db, "UPDATE review SET status = 'closed'");
        }

        var result = f.Service.Submit("round 1 again", "develop");

        Assert.IsTrue(result.CreatedReview);
        Assert.AreEqual("develop", Text(f, "SELECT target_branch FROM review WHERE id = 2"));
    }

    [TestMethod]
    public void Submit_OrphanRef_IsOverwritten()
    {
        using var f = new Fixture();
        var orphanRef = f.RoundRef(1, 1);
        f.Repo.RunGit("update-ref", orphanRef, f.Rev("HEAD"));
        f.Repo.WriteFile("a.txt", "one\n");

        var result = f.Service.Submit("round 1", null);

        Assert.AreEqual(1, result.Round);
        var snapshot = f.ReadRef(orphanRef)!;
        Assert.AreNotEqual(f.Rev("HEAD"), snapshot);
        Assert.AreEqual(Text(f, "SELECT tree_hash FROM round"), f.Rev(snapshot + "^{tree}"));
    }

    [TestMethod]
    public void Submit_RefWriteFails_LeavesNoRows()
    {
        using var f = new Fixture();
        var hook = Path.Combine(f.Repo.Root, ".git", "hooks", "reference-transaction");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(
            hook,
            "#!/bin/sh\n"
            + "[ \"$1\" = prepared ] || exit 0\n"
            + "while read -r old new ref; do\n"
            + "  case \"$ref\" in refs/arv/*) echo \"fatal: arv refs blocked by test hook\" >&2; exit 1;; esac\n"
            + "done\n"
            + "exit 0\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        f.Repo.WriteFile("a.txt", "one\n");

        ArvException? ex = null;
        try
        {
            f.Service.Submit("round 1", null);
        }
        catch (ArvException e)
        {
            ex = e;
        }

        if (ex is null && OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("the reference-transaction hook did not run on this machine.");
        }

        Assert.IsNotNull(ex);
        Assert.IsNotInstanceOfType<ReviewException>(ex);
        StringAssert.StartsWith(ex.Message, "cannot write snapshot ref 'refs/arv/" + f.Store.StoreKey + "/r_1/1': ");
        Assert.AreEqual(0, Count(f, "review"));
        Assert.AreEqual(0, Count(f, "round"));
        Assert.IsNull(f.ReadRef(f.RoundRef(1, 1)));

        // The failure leaves nothing that blocks the next attempt.
        File.Delete(hook);
        Assert.AreEqual(new SubmitResult(new ReviewId(1), 1, 1, false, true), f.Service.Submit("round 1", null));
    }

    [TestMethod]
    public void Submit_NewRound_DoesNotTouchPreviousRoundVerdictThreadsOrComments()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Service.Submit("round 1", null);
        const string ThreadsSql = "SELECT group_concat(id || '|' || review_id || '|' || round_id || '|' || file || '|' || side || '|' || line_start || '|' || line_end || '|' || type || '|' || status || '|' || is_lesson, ';') FROM thread";
        const string CommentsSql = "SELECT group_concat(id || '|' || thread_id || '|' || round_id || '|' || author || '|' || body || '|' || created_at, ';') FROM comment";
        const string Round1Sql = "SELECT verdict || '|' || verdict_note || '|' || summary || '|' || tree_hash FROM round WHERE number = 1";
        using (var db = f.Db())
        {
            Sql.Exec(db, """
                INSERT INTO thread (review_id, round_id, file, side, line_start, line_end, type)
                    SELECT 1, id, 'a.txt', 'new', 1, 1, 'blocking' FROM round WHERE number = 1;
                INSERT INTO comment (thread_id, round_id, author, body, created_at)
                    SELECT 1, id, 'human', 'Fix this', '2026-01-01T00:00:00.000Z' FROM round WHERE number = 1;
                UPDATE round SET verdict = 'changes_requested', verdict_note = 'see thread' WHERE number = 1;
                """);
        }

        var threadsBefore = Text(f, ThreadsSql);
        var commentsBefore = Text(f, CommentsSql);
        var round1Before = Text(f, Round1Sql);
        f.Repo.WriteFile("a.txt", "two\n");

        var result = f.Service.Submit("round 2", null);

        Assert.AreEqual(2, result.Round);
        Assert.AreEqual(threadsBefore, Text(f, ThreadsSql));
        Assert.AreEqual(commentsBefore, Text(f, CommentsSql));
        Assert.AreEqual(round1Before, Text(f, Round1Sql));
        Assert.AreEqual("pending", Text(f, "SELECT verdict FROM round WHERE number = 2"));
        Assert.AreEqual("open", Text(f, "SELECT status FROM review"));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("\t\n")]
    public void Submit_EmptySummary_ThrowsInvalid(string summary)
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.Submit(summary, null));

        Assert.AreEqual(ReviewErrorKind.Invalid, ex.Kind);
        Assert.AreEqual("summary must not be empty.", ex.Message);
        Assert.AreEqual(0, Count(f, "review"));
    }

    [TestMethod]
    public void Submit_NoCommits_ReportsRepositoryState()
    {
        using var repo = new TempGitRepo();
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        using var store = ArvStore.Open(info);
        repo.WriteFile("a.txt", "one\n");

        var ex = Assert.ThrowsExactly<ArvException>(() => new ReviewService(info, store, git).Submit("s", null));

        Assert.AreEqual("repository has no commits; create an initial commit first.", ex.Message);
    }

    [TestMethod]
    public void Submit_UnknownTarget_ReportsContractText()
    {
        using var f = new Fixture();

        var ex = Assert.ThrowsExactly<ArvException>(() => f.Service.Submit("s", "nope"));

        Assert.AreEqual(
            "target branch 'nope' not found (looked for refs/heads/nope and refs/remotes/origin/nope); pass --target.",
            ex.Message);
        Assert.AreEqual(0, Count(f, "review"));
    }

    [TestMethod]
    public void Submit_CommittedArvDirectoryInBase_IsNotCounted()
    {
        // .arv/.gitignore gets committed on main; the snapshot never contains .arv/, so the raw
        // diff has a deletion for it that must not count as a changed file.
        using var f = new Fixture(switchToFeature: false);
        f.Repo.RunGit("add", "-f", ".arv/.gitignore");
        f.Repo.RunGit("commit", "--quiet", "-m", "commit .arv");
        f.Repo.SwitchNewBranch("feature");

        var result = f.Service.Submit("nothing changed", null);

        Assert.AreEqual(0, result.FilesChanged);
        var snapshot = f.ReadRef(f.RoundRef(1, 1))!;
        Assert.IsFalse(f.Repo.RunGit("ls-tree", "-r", "--name-only", snapshot).Contains(".arv", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SubmitTree_UsesGivenTree()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("ignored-by-seam.txt", "not snapshotted\n");
        var mainTree = f.Rev("main^{tree}");

        var result = f.Service.SubmitTree("ready tree", null, mainTree);

        Assert.AreEqual(new SubmitResult(new ReviewId(1), 1, 0, false, true), result);
        Assert.AreEqual(mainTree, Text(f, "SELECT tree_hash FROM round"));
        Assert.AreEqual(mainTree, f.Rev(f.ReadRef(f.RoundRef(1, 1)) + "^{tree}"));
    }

    [TestMethod]
    public void Submit_LeavesWorkTreeIndexHeadAndRefsUntouched()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("README.md", "# changed\n");
        f.Repo.WriteFile("staged.txt", "staged\n");
        f.Repo.RunGit("add", "staged.txt");
        f.Repo.WriteFile("untracked/new.txt", "new\n");
        f.Repo.WriteFile(".gitignore", "*.log\n");
        f.Repo.WriteFile("debug.log", "ignored\n");

        var before = f.Repo.Snapshot(excludeArvRefs: true);
        f.Service.Submit("round 1", null);
        Assert.AreEqual(before, f.Repo.Snapshot(excludeArvRefs: true));

        f.Repo.WriteFile("README.md", "# changed again\n");
        before = f.Repo.Snapshot(excludeArvRefs: true);
        f.Service.Submit("round 2", null);
        Assert.AreEqual(before, f.Repo.Snapshot(excludeArvRefs: true));
    }
}
