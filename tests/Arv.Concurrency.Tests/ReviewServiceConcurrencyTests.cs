using Arv.Core;
using Arv.Core.Tests;
using System.Globalization;
using System.Text;
using Arv.Core.Reviews;
using Arv.Core.Snapshots;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Concurrency.Tests;

/// <summary>
/// US5, SC-006 (core part), research R-CONC-1: parallel <see cref="ReviewService.SubmitTree"/> calls
/// on one branch, each thread with its own <see cref="ArvStore"/> and <see cref="ReviewService"/>.
/// </summary>
[TestClass]
public sealed class ReviewServiceConcurrencyTests
{
    [TestInitialize]
    public void RequireConcurrencyTest() => ConcurrencyGate.Require();

    private const int Parallelism = 10;

    // Generous: SQLite busy_timeout is 10 s; a hang must fail the test, not stall CI.
    private const int TestTimeoutMs = 3 * 60 * 1000;
    private static readonly TimeSpan BarrierTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(150);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [Timeout(TestTimeoutMs, CooperativeCancellation = true)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public async Task ParallelSubmitTree_DifferentTrees_NumbersRoundsOneToTenWithOwnRefs(int iteration)
    {
        _ = iteration;
        using var repo = NewFeatureRepo();
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        var trees = Enumerable.Range(0, Parallelism).Select(i => WriteTree(repo, git, i)).ToArray();
        Assert.AreEqual(Parallelism, trees.Distinct(StringComparer.Ordinal).Count());
        string storeKey;
        using (var store = ArvStore.Open(info))
        {
            storeKey = store.StoreKey;
        }

        var results = await RunParallel(repo, info, i => trees[i]);

        // Round numbers 1…10, no gaps, no duplicates; nothing is "unchanged" (all trees differ).
        CollectionAssert.AreEqual(
            Enumerable.Range(1, Parallelism).ToArray(),
            results.Select(r => r.Round).Order().ToArray());
        Assert.IsTrue(results.All(r => !r.Unchanged));
        Assert.AreEqual(1, results.Count(r => r.CreatedReview));
        Assert.IsTrue(results.All(r => r.Review == new ReviewId(1)));

        using var db = Sql.OpenRaw(Path.Combine(repo.Root, ArvStore.DirectoryName, "arv.db"));
        Assert.AreEqual(
            "1|feature|main|open",
            string.Join(';', Sql.Strings(db, "SELECT id || '|' || branch || '|' || target_branch || '|' || status FROM review")));
        Assert.AreEqual(
            string.Join(';', Enumerable.Range(1, Parallelism)),
            string.Join(';', Sql.Strings(db, "SELECT number FROM round WHERE review_id = 1 ORDER BY number")));
        Assert.AreEqual((long)Parallelism, Sql.Long(db, "SELECT count(*) FROM round"));

        // Each thread's tree is recorded under the number that thread got.
        var dbTrees = new Dictionary<int, string>();
        foreach (var row in Sql.Strings(db, "SELECT number || '|' || tree_hash FROM round"))
        {
            var parts = row.Split('|');
            dbTrees.Add(int.Parse(parts[0], CultureInfo.InvariantCulture), parts[1]);
        }

        for (var i = 0; i < Parallelism; i++)
        {
            Assert.AreEqual(trees[i], dbTrees[results[i].Round], $"thread {i}, round {results[i].Round}");
        }

        // Exactly ten refs under refs/arv/, one per round, each on a commit of that round's tree.
        var expectedRefs = Enumerable.Range(1, Parallelism)
            .Select(n => ArvRefs.RoundRef(storeKey, new ReviewId(1), n))
            .Order(StringComparer.Ordinal)
            .ToArray();
        CollectionAssert.AreEqual(expectedRefs, ListArvRefs(repo));
        for (var n = 1; n <= Parallelism; n++)
        {
            var refName = ArvRefs.RoundRef(storeKey, new ReviewId(1), n);
            Assert.AreEqual("commit", repo.RunGit("cat-file", "-t", refName).Trim(), refName);
            Assert.AreEqual(dbTrees[n], repo.RunGit("rev-parse", refName + "^{tree}").Trim(), refName);
        }
    }

    [TestMethod]
    [Timeout(TestTimeoutMs, CooperativeCancellation = true)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public async Task ParallelSubmitTree_SameTree_RecordsOneRoundAndNineUnchanged(int iteration)
    {
        _ = iteration;
        using var repo = NewFeatureRepo();
        var git = new Git(environment: repo.GitEnvironment);
        var info = RepoLocator.Locate(repo.Root, git);
        var tree = WriteTree(repo, git, 0);
        string storeKey;
        using (var store = ArvStore.Open(info))
        {
            storeKey = store.StoreKey;
        }

        var results = await RunParallel(repo, info, _ => tree);

        Assert.AreEqual(1, results.Count(r => !r.Unchanged));
        Assert.AreEqual(Parallelism - 1, results.Count(r => r.Unchanged));
        Assert.AreEqual(1, results.Count(r => r.CreatedReview));
        Assert.IsTrue(results.All(r => r.Review == new ReviewId(1) && r.Round == 1));

        using var db = Sql.OpenRaw(Path.Combine(repo.Root, ArvStore.DirectoryName, "arv.db"));
        Assert.AreEqual("1|open", string.Join(';', Sql.Strings(db, "SELECT id || '|' || status FROM review")));
        Assert.AreEqual($"1|1|{tree}", string.Join(';', Sql.Strings(db, "SELECT review_id || '|' || number || '|' || tree_hash FROM round")));

        var refName = ArvRefs.RoundRef(storeKey, new ReviewId(1), 1);
        CollectionAssert.AreEqual(new[] { refName }, ListArvRefs(repo));
        Assert.AreEqual(tree, repo.RunGit("rev-parse", refName + "^{tree}").Trim());
    }

    /// <summary>A repo with an initial commit on <c>main</c>, switched to <c>feature</c>.</summary>
    private static TempGitRepo NewFeatureRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        return repo;
    }

    /// <summary>Writes a tree with README.md and a distinct <c>round-i.txt</c> into the object store.</summary>
    private static string WriteTree(TempGitRepo repo, Git git, int index)
    {
        var readme = HashObject(repo, git, "# temp\n");
        var file = HashObject(repo, git, $"content of tree {index.ToString(CultureInfo.InvariantCulture)}\n");
        var listing = $"100644 blob {readme}\tREADME.md\n100644 blob {file}\tround-{index.ToString(CultureInfo.InvariantCulture)}.txt\n";
        return RunWithInput(repo, git, listing, "mktree");
    }

    private static string HashObject(TempGitRepo repo, Git git, string content) =>
        RunWithInput(repo, git, content, "hash-object", "-w", "--stdin");

    private static string RunWithInput(TempGitRepo repo, Git git, string input, params string[] args)
    {
        var result = git.Run(repo.Root, new GitRunOptions { StandardInput = new UTF8Encoding(false).GetBytes(input) }, args);
        if (!result.Success)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {result.Stderr}");
        }

        return result.Stdout.Trim();
    }

    private static string[] ListArvRefs(TempGitRepo repo) =>
        repo.RunGit("for-each-ref", "--format=%(refname)", "refs/arv/")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Starts <see cref="Parallelism"/> threads, each with its own store and service, released together;
    /// result <c>i</c> belongs to thread <c>i</c>.
    /// </summary>
    private async Task<SubmitResult[]> RunParallel(TempGitRepo repo, RepoInfo info, Func<int, string> treeOf)
    {
        using var barrier = new Barrier(Parallelism);
        var tasks = Enumerable.Range(0, Parallelism)
            .Select(i => Task.Factory.StartNew(
                () =>
                {
                    var git = new Git(environment: repo.GitEnvironment);
                    using var store = ArvStore.Open(info);
                    var service = new ReviewService(info, store, git);
                    if (!barrier.SignalAndWait(BarrierTimeout))
                    {
                        throw new TimeoutException("barrier was not released");
                    }

                    return service.SubmitTree($"round from thread {i.ToString(CultureInfo.InvariantCulture)}", null, treeOf(i));
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();

        return await Task.WhenAll(tasks).WaitAsync(RunTimeout, TestContext.CancellationToken);
    }
}
