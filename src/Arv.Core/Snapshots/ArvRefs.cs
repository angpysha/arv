using System.Globalization;
using System.Text;
using Arv.Core.Reviews;

namespace Arv.Core.Snapshots;

/// <summary>
/// Snapshot refs under <c>refs/arv/&lt;store_key&gt;/r_&lt;id&gt;/&lt;round&gt;</c> (docs/plan.md §4.2,
/// R-REF-1, R-REF-2). The store key keeps worktrees with separate databases apart in the shared
/// <c>refs/arv/</c> namespace. This is the only place that knows the ref format.
/// </summary>
public static class ArvRefs
{
    private const string Root = "refs/arv/";
    private const string ZeroSha = "0000000000000000000000000000000000000000";

    /// <summary><c>refs/arv/&lt;key&gt;/r_&lt;id&gt;/&lt;round&gt;</c>.</summary>
    public static string RoundRef(string storeKey, ReviewId review, int round)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        return ReviewPrefix(storeKey, review) + round.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary><c>refs/arv/&lt;key&gt;/r_&lt;id&gt;/</c>, with the trailing slash so <c>r_1</c> never matches <c>r_10</c>.</summary>
    public static string ReviewPrefix(string storeKey, ReviewId review)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeKey);
        return Root + storeKey + "/" + review.Format() + "/";
    }

    /// <summary>
    /// Creates <paramref name="refName"/> only if it does not exist yet. Returns <see langword="false"/>
    /// when the ref already exists; throws <see cref="ArvException"/> on any other failure.
    /// </summary>
    public static bool Create(RepoInfo repo, Git git, string refName, string sha)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        if (TryRead(repo, git, refName) is not null)
        {
            return false;
        }

        var result = git.Run(repo.Root, "update-ref", "-m", "arv snapshot", refName, sha, ZeroSha);
        if (result.Success)
        {
            return true;
        }

        // Lost a race with another writer: report "exists" rather than a failure.
        if (TryRead(repo, git, refName) is not null)
        {
            return false;
        }

        throw Failure(refName, result.Stderr);
    }

    /// <summary>Moves <paramref name="refName"/> from <paramref name="oldSha"/> to <paramref name="newSha"/> (compare-and-swap).</summary>
    public static void Replace(RepoInfo repo, Git git, string refName, string newSha, string oldSha)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var result = git.Run(repo.Root, "update-ref", "-m", "arv snapshot", refName, newSha, oldSha);
        if (!result.Success)
        {
            throw Failure(refName, result.Stderr);
        }
    }

    /// <summary>The sha <paramref name="refName"/> points to, or <see langword="null"/> if it does not exist.</summary>
    public static string? TryRead(RepoInfo repo, Git git, string refName)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var result = git.Run(repo.Root, "rev-parse", "-q", "--verify", refName);
        return result.Success ? result.Stdout.Trim() : null;
    }

    /// <summary>Deletes one ref; a missing ref is not an error.</summary>
    public static void Delete(RepoInfo repo, Git git, string refName)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var result = git.Run(repo.Root, "update-ref", "-d", refName);
        if (!result.Success && TryRead(repo, git, refName) is not null)
        {
            throw Failure(refName, result.Stderr);
        }
    }

    /// <summary>Deletes every ref under <paramref name="prefix"/> (must end with '/'); returns how many were deleted.</summary>
    public static int DeleteReview(RepoInfo repo, Git git, string prefix)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        if (!prefix.StartsWith(Root, StringComparison.Ordinal) || !prefix.EndsWith('/'))
        {
            throw new ArgumentException("prefix must start with refs/arv/ and end with '/'.", nameof(prefix));
        }

        var list = git.Run(repo.Root, "for-each-ref", "--format=delete %(refname)", prefix);
        if (!list.Success)
        {
            throw Failure(prefix, list.Stderr);
        }

        var commands = list.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (commands.Length == 0)
        {
            return 0;
        }

        var input = new StringBuilder();
        foreach (var command in commands)
        {
            input.Append(command).Append('\n');
        }

        var result = git.Run(
            repo.Root,
            new GitRunOptions { StandardInput = new UTF8Encoding(false).GetBytes(input.ToString()) },
            "update-ref", "--stdin");
        if (!result.Success)
        {
            throw Failure(prefix, result.Stderr);
        }

        return commands.Length;
    }

    private static ArvException Failure(string refName, string stderr) =>
        TempIndex.Failure($"cannot write snapshot ref '{refName}'", stderr);
}
