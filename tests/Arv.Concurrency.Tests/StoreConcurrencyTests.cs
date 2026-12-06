using Arv.Core;
using Arv.Core.Tests;
using Arv.Core.Storage;
using Arv.Core.Tests.TestSupport;
using Arv.TestSupport;

namespace Arv.Concurrency.Tests;

[TestClass]
public sealed class StoreConcurrencyTests
{
    [TestInitialize]
    public void RequireConcurrencyTest() => ConcurrencyGate.Require();

    private const int Parallelism = 10;

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public async Task ParallelOpenOnFreshRepository_CreatesSchemaOnce(int iteration)
    {
        _ = iteration;
        using var repo = new TempGitRepo();
        var info = RepoLocator.Locate(repo.Root, new Git());
        using var barrier = new Barrier(Parallelism);

        var tasks = Enumerable.Range(0, Parallelism)
            .Select(_ => Task.Factory.StartNew(
                () =>
                {
                    barrier.SignalAndWait();
                    using var store = ArvStore.Open(info);
                    return store.SchemaVersion;
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();

        var versions = await Task.WhenAll(tasks);

        CollectionAssert.AreEqual(Enumerable.Repeat(2, Parallelism).ToArray(), versions);
        var db = repo.PathOf(".arv/arv.db");
        Assert.AreEqual(2L, Sql.UserVersion(db));
        using var connection = Sql.OpenRaw(db);
        foreach (var table in new[] { "review", "round", "thread", "comment", "meta" })
        {
            Assert.AreEqual(1L, Sql.Long(connection, $"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'"), table);
        }

        Assert.AreEqual(1L, Sql.Long(connection, "SELECT count(*) FROM meta"));
        Assert.AreEqual(1L, Sql.Long(connection, "SELECT count(*) FROM meta WHERE key = 'store_key'"));
        Assert.AreEqual("wal", (string)Sql.Scalar(connection, "PRAGMA journal_mode")!);
    }
}
