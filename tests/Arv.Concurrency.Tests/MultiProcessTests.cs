using Arv.Cli;
using Arv.Cli.Tests;
using Arv.Core;
using Arv.Cli.Tests.TestSupport;
using Arv.TestSupport;
using static Arv.Cli.Tests.TestSupport.ArvRepoHelpers;

namespace Arv.Concurrency.Tests;

/// <summary>US5: concurrent <c>arv</c> processes (SC-005, CLI part of SC-006).</summary>
[TestClass]
[DoNotParallelize]
public sealed class MultiProcessTests
{
    [TestInitialize]
    public void RequireConcurrencyTest() => ConcurrencyGate.Require();

    private const int Parallelism = 10;
    private static readonly TimeSpan AllProcessesTimeout = TimeSpan.FromMinutes(3);

    public TestContext TestContext { get; set; } = null!;

    /// <summary>A fresh repo (initial commit on <c>main</c>, switched to <c>feature</c>), no <c>.arv/</c>.</summary>
    private static TempGitRepo FeatureRepo()
    {
        var repo = new TempGitRepo(withInitialCommit: true);
        repo.SwitchNewBranch("feature");
        return repo;
    }

    [TestMethod]
    [Timeout(5 * 60 * 1000, CooperativeCancellation = true)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public void ParallelShow_OnFreshRepository_CreatesSchemaOnce_AndReportsNoReview(int iteration)
    {
        _ = iteration;
        using var repo = FeatureRepo();
        Assert.IsFalse(Directory.Exists(repo.PathOf(".arv")));

        var results = RunConcurrently(Parallelism, () => RunArv(repo, "show"), AllProcessesTimeout, TestContext.CancellationToken);

        foreach (var result in results)
        {
            var stderr = Lf(result.Stderr);
            Assert.DoesNotContain("database", stderr, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("locked", stderr, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SQLite", stderr, StringComparison.OrdinalIgnoreCase);
            Assert.AreEqual(1, result.ExitCode, result.Stderr);
            Assert.AreEqual("arv: no review for branch 'feature'. Run arv submit -m <summary>.\n", stderr);
            Assert.AreEqual(string.Empty, result.Stdout);
        }

        // The processes, not the verification below, must have created the database.
        Assert.IsTrue(File.Exists(repo.PathOf(".arv/arv.db")));
        using var opened = new OpenedService(repo);
        Assert.AreEqual(2, opened.Store.SchemaVersion);
        using var connection = opened.Store.OpenConnection();
        Assert.AreEqual(2L, Scalar(connection, "PRAGMA user_version"));
        foreach (var table in new[] { "review", "round", "thread", "comment", "meta" })
        {
            Assert.AreEqual(1L, Scalar(connection, $"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'"), table);
        }

        Assert.AreEqual(1L, Scalar(connection, "SELECT count(*) FROM meta"));
        Assert.AreEqual(1L, Scalar(connection, "SELECT count(*) FROM meta WHERE key = 'store_key'"));
        Assert.AreEqual(0L, Scalar(connection, "SELECT count(*) FROM review"));
        Assert.IsEmpty(SnapshotRefs(repo));
    }

    [TestMethod]
    [Timeout(5 * 60 * 1000, CooperativeCancellation = true)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public void ParallelSubmit_SameState_CreatesOneReviewOneRoundOneRef(int iteration)
    {
        _ = iteration;
        using var repo = FeatureRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("dir/b.txt", "b\n");

        var results = RunConcurrently(Parallelism, () => RunArv(repo, "submit", "-m", "x"), AllProcessesTimeout, TestContext.CancellationToken);

        foreach (var result in results)
        {
            Assert.AreEqual(0, result.ExitCode, result.Stderr);
            Assert.AreEqual(string.Empty, result.Stderr);
            StringAssert.StartsWith(Lf(result.Stdout), "review: r_1\nround: 1\nfiles: 2\n");
        }

        var created = results.Where(r => !Lf(r.Stdout).Contains("\nunchanged: true\n", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(1, created, string.Join("\n---\n", results.Select(r => r.Stdout)));
        Assert.AreEqual(
            "review: r_1\nround: 1\nfiles: 2\nnext: Run arv wait r_1 to block until the human verdict.\n",
            Lf(created[0].Stdout));

        using var opened = new OpenedService(repo);
        using var connection = opened.Store.OpenConnection();
        Assert.AreEqual(1L, Scalar(connection, "SELECT count(*) FROM review"));
        Assert.AreEqual(1L, Scalar(connection, "SELECT count(*) FROM round"));
        var state = opened.Service.FindForBranch("feature");
        Assert.IsNotNull(state);
        Assert.HasCount(1, state.Rounds);

        var refs = SnapshotRefs(repo);
        Assert.HasCount(1, refs);
        StringAssert.EndsWith(refs[0], "/r_1/1");
        Assert.AreEqual(state.Rounds[0].TreeHash, repo.RunGit("rev-parse", refs[0] + "^{tree}").Trim());
    }

    private static object? Scalar(Microsoft.Data.Sqlite.SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
