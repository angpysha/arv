namespace Arv.Core.Gate;

/// <summary>
/// <c>arv gate --pre-push</c> (FR-032, R-PUSH-1): one decision per ref git is about to push. A ref
/// that adds no commits beyond <c>refs/remotes/&lt;remote&gt;/*</c> passes; otherwise the tree of its
/// local sha (without <c>.arv/</c>) must equal the approved tree of its branch's review.
/// </summary>
public static class PrePushEvaluator
{
    private const string HeadRef = "HEAD";
    private const string HeadsPrefix = "refs/heads/";
    private const string DeleteRef = "(delete)";

    /// <summary>
    /// Decisions for the stdin lines of git's <c>pre-push</c> hook
    /// (<c>&lt;local ref&gt; &lt;local sha&gt; &lt;remote ref&gt; &lt;remote sha&gt;</c>). Empty lines and
    /// deletions are skipped; every other line gives one entry, open or closed. A failure on one line
    /// (git, database, malformed input) closes that line with <see cref="GateReasons.Failed"/> only.
    /// </summary>
    /// <param name="remote">The remote name git passes as the hook's first argument (a URL matches no remote-tracking refs, so every commit counts as new).</param>
    public static IReadOnlyList<(string RemoteRef, GateDecision Decision)> Evaluate(RepoInfo repo, Git git, string remote, IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(lines);

        var results = new List<(string RemoteRef, GateDecision Decision)>();
        foreach (var raw in lines)
        {
            var line = (raw ?? string.Empty).TrimEnd('\r', '\n').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 4)
            {
                results.Add((line, GateReasons.Failed($"malformed pre-push line '{line}'")));
                continue;
            }

            var (localRef, localSha, remoteRef) = (fields[0], fields[1], fields[2]);
            if (string.Equals(localRef, DeleteRef, StringComparison.Ordinal) || IsZeroSha(localSha))
            {
                continue;
            }

            if (!IsSha(localSha))
            {
                results.Add((remoteRef, GateReasons.Failed($"malformed object name '{localSha}' in pre-push line")));
                continue;
            }

            GateDecision decision;
            try
            {
                decision = EvaluateRef(repo, git, remote, localRef, localSha);
            }
            catch (ArvException e)
            {
                decision = GateReasons.Failed(e.Message);
            }

            results.Add((remoteRef, decision));
        }

        return results;
    }

    private static GateDecision EvaluateRef(RepoInfo repo, Git git, string remote, string localRef, string sha)
    {
        var fresh = git.Run(repo.Root, "rev-list", "-n", "1", sha, "--not", "--remotes=" + remote);
        if (!fresh.Success)
        {
            throw new ArvException($"cannot list new commits of '{localRef}': {fresh.Stderr.Trim()}");
        }

        if (fresh.Stdout.Trim().Length == 0)
        {
            return GateDecision.Pass;
        }

        string branch;
        if (localRef.StartsWith(HeadsPrefix, StringComparison.Ordinal) && localRef.Length > HeadsPrefix.Length)
        {
            branch = localRef[HeadsPrefix.Length..];
        }
        else if (string.Equals(localRef, HeadRef, StringComparison.Ordinal))
        {
            if (!GateEvaluator.TryGetBranch(repo, git, out branch, out var closed))
            {
                return closed;
            }
        }
        else
        {
            var found = BranchAt(repo, git, sha);
            if (found is null)
            {
                return GateReasons.NoReview(localRef);
            }

            branch = found;
        }

        var state = ApprovalLookup.Find(repo, git, branch);
        if (GateEvaluator.CheckApproval(state, branch) is { } notApproved)
        {
            return notApproved;
        }

        var approved = state!;
        if (!string.Equals(TreeNormalizer.WithoutArv(repo, git, sha), approved.Tree, StringComparison.Ordinal))
        {
            return GateReasons.HeadMismatch(approved.Review, approved.Round);
        }

        return GateDecision.Open(approved.Review.Format(), approved.Round);
    }

    /// <summary>The first (ordinal) local branch whose tip is <paramref name="sha"/>; <c>null</c> if none.</summary>
    private static string? BranchAt(RepoInfo repo, Git git, string sha)
    {
        var result = git.Run(repo.Root, "for-each-ref", "--points-at", sha, "--format=%(refname)", HeadsPrefix);
        if (!result.Success)
        {
            throw new ArvException($"cannot find the branch of '{sha}': {result.Stderr.Trim()}");
        }

        return result.Stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(r => r.StartsWith(HeadsPrefix, StringComparison.Ordinal) && r.Length > HeadsPrefix.Length)
            .Select(r => r[HeadsPrefix.Length..])
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static bool IsZeroSha(string sha) => sha.Length > 0 && sha.All(c => c == '0');

    private static bool IsSha(string sha) =>
        (sha.Length == 40 || sha.Length == 64) && sha.All(char.IsAsciiHexDigit);
}
