using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Storage;
using Arv.TestSupport;

namespace Arv.Cli.Tests.TestSupport;

/// <summary>An opened store with a <see cref="ReviewService"/> on the same repository; disposes the store.</summary>
internal sealed class OpenedService : IDisposable
{
    public OpenedService(TempGitRepo repo)
    {
        Git = new Git(environment: repo.GitEnvironment);
        Info = RepoLocator.Locate(repo.Root, Git);
        Store = ArvStore.Open(Info);
        Service = new ReviewService(Info, Store, Git);
    }

    public Git Git { get; }

    public RepoInfo Info { get; }

    public ArvStore Store { get; }

    public ReviewService Service { get; }

    public void Dispose() => Store.Dispose();
}

/// <summary>Shared helpers for tests that drive the <c>arv</c> apphost against a <see cref="TempGitRepo"/>.</summary>
internal static class ArvRepoHelpers
{
    /// <summary>Runs arv in the repo root with the repo's isolated git config (no global/system config leaks in).</summary>
    public static ProcessResult RunArv(TempGitRepo repo, params string[] args) =>
        ArvProcess.RunExecutable(
            ArvProcess.ApphostPath,
            repo.Root,
            args,
            repo.GitEnvironment.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal),
            ArvProcess.DefaultTimeout);

    public static string Lf(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Non-empty lines of git output, tolerant of '\r\n'.</summary>
    public static string[] Lines(string output) =>
        Lf(output).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Refs under <c>refs/arv/</c>.</summary>
    public static string[] SnapshotRefs(TempGitRepo repo) =>
        Lines(repo.RunGit("for-each-ref", "--format=%(refname)", "refs/arv/"));

    /// <summary>
    /// Starts <paramref name="count"/> copies of <paramref name="run"/> on dedicated threads released by a
    /// common <see cref="Barrier"/>, and waits for all of them within <paramref name="timeout"/>.
    /// </summary>
    public static ProcessResult[] RunConcurrently(int count, Func<ProcessResult> run, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var barrier = new Barrier(count);
        var tasks = Enumerable.Range(0, count)
            .Select(_ => Task.Factory.StartNew(
                () =>
                {
                    if (!barrier.SignalAndWait(TimeSpan.FromSeconds(30), cancellationToken))
                    {
                        throw new TimeoutException("not all participants reached the start barrier.");
                    }

                    return run();
                },
                cancellationToken,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();

        return Task.WhenAll(tasks).WaitAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }
}
