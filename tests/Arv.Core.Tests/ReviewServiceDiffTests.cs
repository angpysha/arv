using Arv.Core.Diffs;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Core.Tests;

/// <summary>US2: <see cref="ReviewService.GetRoundDiff"/> and <see cref="ReviewService.GetInterdiff"/> (FR-019…FR-023, SC-002).</summary>
[TestClass]
public sealed class ReviewServiceDiffTests
{
    private const string MissingSha = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>, plus an opened store.</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Repo = new TempGitRepo(withInitialCommit: true);
            Repo.SwitchNewBranch("feature");
            Git = new Git(environment: Repo.GitEnvironment);
            Info = RepoLocator.Locate(Repo.Root, Git);
            Store = ArvStore.Open(Info);
            Service = new ReviewService(Info, Store, Git);
        }

        public TempGitRepo Repo { get; }

        public Git Git { get; }

        public RepoInfo Info { get; }

        public ArvStore Store { get; }

        public ReviewService Service { get; }

        public ReviewId Submit(string summary)
        {
            var result = Service.Submit(summary, null);
            Assert.IsFalse(result.Unchanged, "the test expected a new round");
            return result.Review;
        }

        public void Exec(string sql)
        {
            using var db = Sql.OpenRaw(Store.DatabasePath);
            Sql.Exec(db, sql);
        }

        public void Dispose()
        {
            Store.Dispose();
            Repo.Dispose();
        }
    }

    private static string Multiline(string prefix, int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"{prefix} line {i}\n"));

    private static FileDiff Entry(TreeDiff diff, string path) =>
        diff.Files.SingleOrDefault(f => f.Path == path) ?? throw new AssertFailedException($"'{path}' is not in the diff");

    private static string[] Paths(TreeDiff diff) => diff.Files.Select(f => f.Path).ToArray();

    private static DiffLine[] Changed(FileDiff file) =>
        file.Hunks.SelectMany(h => h.Lines).Where(l => l.Kind != DiffLineKind.Context).ToArray();

    // ---- round diff (FR-019) ---------------------------------------------------------------

    [TestMethod]
    public void RoundDiff_RoundTwo_ContainsAllBranchChangesAgainstBase()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("committed.txt", "committed\n");
        f.Repo.Commit("on feature");
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        f.Repo.WriteFile("a.txt", "one\ntwo\n");
        f.Repo.WriteFile("README.md", "# changed\n");
        f.Submit("round 2");

        var diff = f.Service.GetRoundDiff(id, 2);

        CollectionAssert.AreEqual(new[] { "README.md", "a.txt", "committed.txt" }, Paths(diff));
        Assert.AreEqual(FileChangeStatus.Modified, Entry(diff, "README.md").Status);
        Assert.AreEqual(FileChangeStatus.Added, Entry(diff, "a.txt").Status);
        Assert.AreEqual(2, Entry(diff, "a.txt").Added);
        Assert.AreEqual(FileChangeStatus.Added, Entry(diff, "committed.txt").Status);
    }

    [TestMethod]
    public void RoundDiff_RoundOne_IsBaseTreeToSnapshot_WithLineNumbers()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("README.md", "# temp\nmore\n");
        var id = f.Submit("round 1");

        var diff = f.Service.GetRoundDiff(id, 1);

        var readme = Entry(diff, "README.md");
        Assert.AreEqual(1, diff.Files.Count);
        Assert.AreEqual(FileChangeStatus.Modified, readme.Status);
        var added = Changed(readme).Single();
        Assert.AreEqual(DiffLineKind.Added, added.Kind);
        Assert.AreEqual("more", added.Text);
        Assert.AreEqual(2, added.NewLine);
        Assert.IsNull(added.OldLine);
    }

    [TestMethod]
    public void RoundDiff_IsReproducible_FromStoredObjects_AndLeavesRepoUntouched()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        var first = f.Service.GetRoundDiff(id, 1);
        f.Repo.WriteFile("a.txt", "changed in the work tree, not submitted\n");
        f.Repo.WriteFile("b.txt", "untracked\n");
        var before = f.Repo.Snapshot();

        var again = f.Service.GetRoundDiff(id, 1);
        _ = f.Service.GetInterdiff(id, 1, 1);

        Assert.AreEqual(before, f.Repo.Snapshot());
        CollectionAssert.AreEqual(Paths(first), Paths(again));
        Assert.AreEqual("one", Changed(Entry(again, "a.txt")).Single().Text);
    }

    // ---- interdiff (FR-020, SC-002) --------------------------------------------------------

    [TestMethod]
    public void Interdiff_SC002_OneAddedLineAndOneNewFile()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        f.Repo.WriteFile("README.md", "# changed in both rounds\n");
        var id = f.Submit("round 1");
        f.Repo.WriteFile("a.txt", "one\ntwo\n");
        f.Repo.WriteFile("src/new.txt", "new\n");
        f.Submit("round 2");

        var diff = f.Service.GetInterdiff(id, 1, 2);

        CollectionAssert.AreEqual(new[] { "a.txt", "src/new.txt" }, Paths(diff));
        var a = Entry(diff, "a.txt");
        Assert.AreEqual(FileChangeStatus.Modified, a.Status);
        Assert.AreEqual(1, a.Added);
        Assert.AreEqual(0, a.Deleted);
        var line = Changed(a).Single();
        Assert.AreEqual(DiffLineKind.Added, line.Kind);
        Assert.AreEqual("two", line.Text);
        Assert.AreEqual(2, line.NewLine);
        var added = Entry(diff, "src/new.txt");
        Assert.AreEqual(FileChangeStatus.Added, added.Status);
        Assert.AreEqual("new", Changed(added).Single().Text);
    }

    [TestMethod]
    public void Interdiff_ChangedDeletedRenamed_BetweenRounds()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("change.txt", "keep\nold text\n");
        f.Repo.WriteFile("delete.txt", "bye\n");
        f.Repo.WriteFile("rename.txt", Multiline("same", 20));
        f.Repo.WriteFile("same.txt", "same in both\n");
        var id = f.Submit("round 1");
        f.Repo.WriteFile("change.txt", "keep\nnew text\n");
        File.Delete(f.Repo.PathOf("delete.txt"));
        f.Repo.CreateDirectory("moved");
        File.Move(f.Repo.PathOf("rename.txt"), f.Repo.PathOf("moved/renamed.txt"));
        f.Submit("round 2");

        var diff = f.Service.GetInterdiff(id, 1, 2);

        CollectionAssert.AreEquivalent(new[] { "change.txt", "delete.txt", "moved/renamed.txt" }, Paths(diff));

        var changed = Changed(Entry(diff, "change.txt"));
        Assert.AreEqual(FileChangeStatus.Modified, Entry(diff, "change.txt").Status);
        CollectionAssert.AreEqual(new[] { DiffLineKind.Deleted, DiffLineKind.Added }, changed.Select(l => l.Kind).ToArray());
        Assert.AreEqual("old text", changed[0].Text);
        Assert.AreEqual(2, changed[0].OldLine);
        Assert.AreEqual("new text", changed[1].Text);
        Assert.AreEqual(2, changed[1].NewLine);

        var deleted = Entry(diff, "delete.txt");
        Assert.AreEqual(FileChangeStatus.Deleted, deleted.Status);
        Assert.AreEqual(1, deleted.Deleted);

        var renamed = Entry(diff, "moved/renamed.txt");
        Assert.AreEqual(FileChangeStatus.Renamed, renamed.Status);
        Assert.AreEqual("rename.txt", renamed.OldPath);
        Assert.AreEqual(0, renamed.Hunks.Count);
    }

    [TestMethod]
    public void Interdiff_ReversedOrder_IsTheReverseDiff()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        f.Repo.WriteFile("a.txt", "one\ntwo\n");
        f.Repo.WriteFile("b.txt", "b\n");
        f.Submit("round 2");

        var diff = f.Service.GetInterdiff(id, 2, 1);

        CollectionAssert.AreEqual(new[] { "a.txt", "b.txt" }, Paths(diff));
        var line = Changed(Entry(diff, "a.txt")).Single();
        Assert.AreEqual(DiffLineKind.Deleted, line.Kind);
        Assert.AreEqual("two", line.Text);
        Assert.AreEqual(FileChangeStatus.Deleted, Entry(diff, "b.txt").Status);
    }

    [TestMethod]
    public void Interdiff_SameRound_IsEmpty_WithoutTouchingGit()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        // Objects that do not exist: any git call would fail, so an empty result proves none was made.
        f.Exec($"UPDATE round SET tree_hash = '{MissingSha}', base_sha = '{MissingSha}'");

        var diff = f.Service.GetInterdiff(id, 1, 1);

        Assert.AreEqual(0, diff.Files.Count);
    }

    [TestMethod]
    public void Interdiff_WhenBaseMoved_ContainsTargetChanges()
    {
        // Documented behaviour (spec Assumptions): the interdiff compares snapshots, so changes that
        // arrive with a new base (target moved forward and merged in) show up too.
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        // a.txt stays untracked across the switches; only from-main.txt is committed on main.
        f.Repo.RunGit("switch", "--quiet", "main");
        f.Repo.WriteFile("from-main.txt", "main\n");
        f.Repo.RunGit("add", "from-main.txt");
        f.Repo.RunGit("commit", "--quiet", "-m", "on main");
        f.Repo.RunGit("switch", "--quiet", "feature");
        f.Repo.RunGit("merge", "--quiet", "--no-edit", "main");
        f.Submit("round 2");

        var diff = f.Service.GetInterdiff(id, 1, 2);

        CollectionAssert.AreEqual(new[] { "from-main.txt" }, Paths(diff));
        Assert.AreEqual(FileChangeStatus.Added, diff.Files[0].Status);
    }

    // ---- errors ----------------------------------------------------------------------------

    [TestMethod]
    public void UnknownReview_IsNotFound()
    {
        using var f = new Fixture();

        var round = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundDiff(new ReviewId(9), 1));
        var inter = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetInterdiff(new ReviewId(9), 1, 2));

        Assert.AreEqual(ReviewErrorKind.NotFound, round.Kind);
        Assert.AreEqual("review r_9 not found.", round.Message);
        Assert.AreEqual(ReviewErrorKind.NotFound, inter.Kind);
        Assert.AreEqual("review r_9 not found.", inter.Message);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(-1)]
    public void UnknownRound_IsNotFound(int round)
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        var expected = $"round {round} of review r_1 not found.";

        var diff = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundDiff(id, round));
        var from = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetInterdiff(id, round, 1));
        var to = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetInterdiff(id, 1, round));
        var same = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetInterdiff(id, round, round));

        foreach (var ex in new[] { diff, from, to, same })
        {
            Assert.AreEqual(ReviewErrorKind.NotFound, ex.Kind);
            Assert.AreEqual(expected, ex.Message);
        }
    }

    [TestMethod]
    [DataRow("tree_hash")]
    [DataRow("base_sha")]
    public void RoundDiff_MissingObjects_IsNotFound(string column)
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        f.Exec($"UPDATE round SET {column} = '{MissingSha}'");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetRoundDiff(id, 1));

        Assert.AreEqual(ReviewErrorKind.NotFound, ex.Kind);
        Assert.AreEqual("snapshot objects for r_1 round 1 are no longer available", ex.Message);
    }

    [TestMethod]
    public void Interdiff_MissingObjects_NamesTheRound()
    {
        using var f = new Fixture();
        f.Repo.WriteFile("a.txt", "one\n");
        var id = f.Submit("round 1");
        f.Repo.WriteFile("a.txt", "two\n");
        f.Submit("round 2");
        f.Exec($"UPDATE round SET tree_hash = '{MissingSha}' WHERE number = 2");

        var ex = Assert.ThrowsExactly<ReviewException>(() => f.Service.GetInterdiff(id, 1, 2));

        Assert.AreEqual(ReviewErrorKind.NotFound, ex.Kind);
        Assert.AreEqual("snapshot objects for r_1 round 2 are no longer available", ex.Message);
    }
}
