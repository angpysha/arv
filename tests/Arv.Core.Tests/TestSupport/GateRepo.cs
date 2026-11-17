using Arv.Core;
using Arv.Core.Reviews;
using Arv.Core.Storage;

namespace Arv.TestSupport;

/// <summary>
/// A <see cref="TempGitRepo"/> with an initial commit on <c>main</c>, switched to <c>feature</c>, for
/// gate tests (spec 006). The store (and with it <c>.arv/</c>) is opened lazily on the first
/// <see cref="Submit"/>, so a fresh instance has no <c>.arv/</c>. Uses public Arv.Core API only, so
/// the file can be linked into other test projects next to <c>TempGitRepo.cs</c>.
/// </summary>
public sealed class GateRepo : IDisposable
{
    private ArvStore? store;
    private ReviewService? service;

    public GateRepo()
    {
        Temp = new TempGitRepo(withInitialCommit: true);
        Temp.SwitchNewBranch("feature");
        Git = new Git(environment: Temp.GitEnvironment);
        Repo = RepoLocator.Locate(Temp.Root, Git);
    }

    /// <summary>The underlying throwaway repository (files, raw git, snapshots).</summary>
    public TempGitRepo Temp { get; }

    /// <summary>Git with the repository's isolated global/system config.</summary>
    public Git Git { get; }

    /// <summary>The located work tree.</summary>
    public RepoInfo Repo { get; }

    /// <summary>The store; opening it creates <c>.arv/</c> and its <c>.gitignore</c>.</summary>
    public ArvStore Store => store ??= ArvStore.Open(Repo);

    /// <summary>A review service over <see cref="Store"/>.</summary>
    public ReviewService Service => service ??= new ReviewService(Repo, Store, Git);

    /// <summary>Result of the latest <see cref="Submit"/>; null before the first one.</summary>
    public SubmitResult? Last { get; private set; }

    /// <summary>Snapshots the work tree as a new round of the <c>feature</c> review (target <c>main</c>).</summary>
    public SubmitResult Submit(string summary = "round")
    {
        Last = Service.Submit(summary, null);
        return Last;
    }

    /// <summary>Approves the latest submitted round.</summary>
    public void Approve() => Verdict(Arv.Core.Reviews.Verdict.Approved);

    /// <summary>Requests changes on the latest submitted round.</summary>
    public void RequestChanges() => Verdict(Arv.Core.Reviews.Verdict.ChangesRequested);

    /// <summary>Snapshot tree of the latest submitted round.</summary>
    public string LatestTree()
    {
        var last = Last ?? throw new InvalidOperationException("nothing submitted yet");
        return Service.Get(last.Review).Rounds.Single(r => r.Number == last.Round).TreeHash;
    }

    private void Verdict(Verdict verdict)
    {
        var last = Last ?? throw new InvalidOperationException("nothing submitted yet");
        Service.SetVerdict(last.Review, last.Round, verdict, null);
    }

    public void Dispose()
    {
        store?.Dispose();
        Temp.Dispose();
    }
}
