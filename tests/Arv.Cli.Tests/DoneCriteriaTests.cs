using Arv.Cli.Tests.TestSupport;
using Arv.Core.Diffs;
using Arv.Core.Reviews;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Cli.Tests;

/// <summary>
/// The plan's done criteria for 002 (SC-001…SC-003) end to end: rounds are created by the <c>arv</c>
/// apphost, then checked through git refs and <see cref="ReviewService"/> on the same repository.
/// The state follows quickstart.md scenario 3.
/// </summary>
[TestClass]
public sealed class DoneCriteriaTests
{
    /// <summary>Quickstart scenario 3, before the first submit.</summary>
    private static TempGitRepo ScenarioRepo()
    {
        var repo = new TempGitRepo();
        repo.WriteFile("a.txt", "one\ntwo\n");
        repo.Commit("init");
        repo.SwitchNewBranch("feature");
        repo.WriteFile("a.txt", "one\nTWO\n");
        repo.WriteFile("new/dir/b.txt", "hi\n");
        repo.WriteFile("ignored.log", "x\n");
        repo.WriteFile(".gitignore", "*.log\n");
        return repo;
    }

    private static void AssertSubmitted(ProcessResult result, int round, int files)
    {
        Assert.AreEqual(0, result.ExitCode, result.Stderr);
        Assert.AreEqual(string.Empty, result.Stderr);
        StringAssert.StartsWith(
            Lf(result.Stdout),
            FormattableString.Invariant($"review: r_1\nround: {round}\nfiles: {files}\nnext: "));
    }

    private static string RoundRef(OpenedService opened, int round) =>
        Arv.Core.Snapshots.ArvRefs.RoundRef(opened.Store.StoreKey, new ReviewId(1), round);

    private static DiffLine[] Changed(FileDiff file) =>
        file.Hunks.SelectMany(h => h.Lines).Where(l => l.Kind != DiffLineKind.Context).ToArray();

    [TestMethod]
    public void TwoSubmits_GiveOneReviewWithTwoRounds_EachRefPointsToItsSnapshot()
    {
        using var repo = ScenarioRepo();

        AssertSubmitted(RunArv(repo, "submit", "-m", "first"), round: 1, files: 3);
        repo.WriteFile("a.txt", "one\nTWO\nthree\n");
        AssertSubmitted(RunArv(repo, "submit", "-m", "second"), round: 2, files: 3);
        var again = RunArv(repo, "submit", "-m", "again");
        Assert.AreEqual(0, again.ExitCode, again.Stderr);
        StringAssert.Contains(Lf(again.Stdout), "\nunchanged: true\n");

        using var opened = new OpenedService(repo);
        var state = opened.Service.Get(new ReviewId(1));
        Assert.AreEqual("feature", state.Review.Branch);
        Assert.AreEqual("main", state.Review.TargetBranch);
        CollectionAssert.AreEqual(new[] { 1, 2 }, state.Rounds.Select(r => r.Number).ToArray());
        CollectionAssert.AreEqual(new[] { "first", "second" }, state.Rounds.Select(r => r.Summary).ToArray());
        Assert.AreNotEqual(state.Rounds[0].TreeHash, state.Rounds[1].TreeHash);

        var refs = SnapshotRefs(repo);
        CollectionAssert.AreEquivalent(new[] { RoundRef(opened, 1), RoundRef(opened, 2) }, refs);
        foreach (var round in state.Rounds)
        {
            var refName = RoundRef(opened, round.Number);
            Assert.AreEqual(round.TreeHash, repo.RunGit("rev-parse", refName + "^{tree}").Trim());
        }

        Assert.AreEqual("one\nTWO\n", Lf(repo.RunGit("show", RoundRef(opened, 1) + ":a.txt")));
        Assert.AreEqual("one\nTWO\nthree\n", Lf(repo.RunGit("show", RoundRef(opened, 2) + ":a.txt")));

        // show reports the latest round.
        var show = RunArv(repo, "show");
        Assert.AreEqual(0, show.ExitCode, show.Stderr);
        StringAssert.Contains(Lf(show.Stdout), "round: 2\n");
        StringAssert.Contains(Lf(show.Stdout), "verdict: pending\n");
    }

    [TestMethod]
    public void Interdiff_Round1To2_IsExactlyOneAddedLine()
    {
        using var repo = ScenarioRepo();
        AssertSubmitted(RunArv(repo, "submit", "-m", "first"), round: 1, files: 3);
        repo.WriteFile("a.txt", "one\nTWO\nthree\n");
        AssertSubmitted(RunArv(repo, "submit", "-m", "second"), round: 2, files: 3);

        using var opened = new OpenedService(repo);
        var diff = opened.Service.GetInterdiff(new ReviewId(1), 1, 2);

        Assert.HasCount(1, diff.Files);
        var file = diff.Files[0];
        Assert.AreEqual("a.txt", file.Path);
        Assert.AreEqual(FileChangeStatus.Modified, file.Status);
        Assert.AreEqual(1, file.Added);
        Assert.AreEqual(0, file.Deleted);
        var changed = Changed(file);
        Assert.HasCount(1, changed);
        Assert.AreEqual(DiffLineKind.Added, changed[0].Kind);
        Assert.AreEqual("three", changed[0].Text);
        Assert.AreEqual(3, changed[0].NewLine);
    }

    [TestMethod]
    public void Interdiff_ChangeAddDeleteRename_ListsExactlyTheDifferences()
    {
        using var repo = new TempGitRepo();
        repo.WriteFile("keep.txt", "same\n");
        repo.Commit("init");
        repo.SwitchNewBranch("feature");
        repo.WriteFile("change.txt", "a\nb\nc\n");
        repo.WriteFile("gone.txt", "bye\n");
        repo.WriteFile("old/name.txt", "line 1\nline 2\nline 3\nline 4\nline 5\n");
        repo.WriteFile("untouched.txt", "stays\n");
        AssertSubmitted(RunArv(repo, "submit", "-m", "first"), round: 1, files: 4);

        repo.WriteFile("change.txt", "a\nB\nc\n");
        File.Delete(repo.PathOf("gone.txt"));
        repo.WriteFile("added.txt", "hello\n");
        Directory.CreateDirectory(repo.PathOf("new"));
        File.Move(repo.PathOf("old/name.txt"), repo.PathOf("new/name.txt"));
        AssertSubmitted(RunArv(repo, "submit", "-m", "second"), round: 2, files: 4);

        using var opened = new OpenedService(repo);
        var diff = opened.Service.GetInterdiff(new ReviewId(1), 1, 2);

        var byPath = diff.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(
            new[] { "added.txt", "change.txt", "gone.txt", "new/name.txt" },
            byPath.Keys.ToArray(),
            string.Join(", ", byPath.Keys));

        var change = byPath["change.txt"];
        Assert.AreEqual(FileChangeStatus.Modified, change.Status);
        var changeLines = Changed(change);
        Assert.HasCount(2, changeLines);
        Assert.AreEqual(DiffLineKind.Deleted, changeLines[0].Kind);
        Assert.AreEqual("b", changeLines[0].Text);
        Assert.AreEqual(DiffLineKind.Added, changeLines[1].Kind);
        Assert.AreEqual("B", changeLines[1].Text);

        var added = byPath["added.txt"];
        Assert.AreEqual(FileChangeStatus.Added, added.Status);
        CollectionAssert.AreEqual(new[] { "hello" }, Changed(added).Select(l => l.Text).ToArray());

        var gone = byPath["gone.txt"];
        Assert.AreEqual(FileChangeStatus.Deleted, gone.Status);
        Assert.IsTrue(Changed(gone).All(l => l.Kind == DiffLineKind.Deleted));
        CollectionAssert.AreEqual(new[] { "bye" }, Changed(gone).Select(l => l.Text).ToArray());

        var renamed = byPath["new/name.txt"];
        Assert.AreEqual(FileChangeStatus.Renamed, renamed.Status);
        Assert.AreEqual("old/name.txt", renamed.OldPath);
        Assert.AreEqual(0, renamed.Added);
        Assert.AreEqual(0, renamed.Deleted);
        Assert.IsEmpty(Changed(renamed));
    }

    [TestMethod]
    public void Snapshot_ContainsNewNestedFile_ButNotIgnoredFileOrArvDirectory()
    {
        using var repo = ScenarioRepo();

        AssertSubmitted(RunArv(repo, "submit", "-m", "first"), round: 1, files: 3);
        Assert.IsTrue(Directory.Exists(repo.PathOf(".arv")), "submit must have created .arv/ before the check");

        using var opened = new OpenedService(repo);
        var tree = Lines(repo.RunGit("ls-tree", "-r", "--name-only", RoundRef(opened, 1)));
        CollectionAssert.AreEquivalent(new[] { ".gitignore", "a.txt", "new/dir/b.txt" }, tree, string.Join(", ", tree));
        Assert.IsFalse(tree.Any(p => p.StartsWith(".arv", StringComparison.Ordinal)));
        CollectionAssert.DoesNotContain(tree, "ignored.log");

        var roundDiff = opened.Service.GetRoundDiff(new ReviewId(1), 1);
        var byPath = roundDiff.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        CollectionAssert.AreEquivalent(new[] { ".gitignore", "a.txt", "new/dir/b.txt" }, byPath.Keys.ToArray());
        Assert.AreEqual(FileChangeStatus.Added, byPath["new/dir/b.txt"].Status);
        Assert.AreEqual(FileChangeStatus.Added, byPath[".gitignore"].Status);
        Assert.AreEqual(FileChangeStatus.Modified, byPath["a.txt"].Status);
        CollectionAssert.AreEqual(new[] { "hi" }, Changed(byPath["new/dir/b.txt"]).Select(l => l.Text).ToArray());
    }
}
