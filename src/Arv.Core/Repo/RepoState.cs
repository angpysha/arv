namespace Arv.Core.Repo;

/// <summary>The checked-out branch. <paramref name="Branch"/> is the short name (no <c>refs/heads/</c>), <paramref name="Sha"/> the commit at HEAD.</summary>
public sealed record HeadState(string Branch, string Sha);

/// <summary>
/// A resolved target branch: <paramref name="Name"/> as given, <paramref name="RefName"/> the full ref it
/// resolved to (<c>refs/heads/&lt;t&gt;</c> or <c>refs/remotes/origin/&lt;t&gt;</c>), <paramref name="Sha"/> its commit.
/// </summary>
public sealed record ResolvedTarget(string Name, string RefName, string Sha);

/// <summary>Reads HEAD, resolves the target branch and the merge base (research R-HEAD-1). Never touches the network.</summary>
public static class RepoState
{
    public const string NoCommits = "repository has no commits; create an initial commit first.";
    public const string DetachedHead = "HEAD is detached; switch to a branch first.";

    private const string HeadsPrefix = "refs/heads/";
    private const string OriginPrefix = "refs/remotes/origin/";

    /// <summary>The current branch and its commit; <see cref="ArvException"/> when there are no commits or HEAD is detached.</summary>
    public static HeadState GetHead(RepoInfo repo, Git git)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        // Commits first: on an unborn HEAD symbolic-ref still succeeds and prints the branch name.
        var sha = git.Run(repo.Root, "rev-parse", "-q", "--verify", "HEAD^{commit}");
        if (!sha.Success)
        {
            ThrowIfUnexpected(sha, "rev-parse");
            throw new ArvException(NoCommits);
        }

        var branch = git.Run(repo.Root, "symbolic-ref", "-q", "--short", "HEAD");
        if (!branch.Success)
        {
            ThrowIfUnexpected(branch, "symbolic-ref");
            throw new ArvException(DetachedHead);
        }

        return new HeadState(branch.Stdout.Trim(), sha.Stdout.Trim());
    }

    /// <summary>
    /// Resolves <paramref name="name"/> as <c>refs/heads/&lt;name&gt;</c>, then <c>refs/remotes/origin/&lt;name&gt;</c>.
    /// Full ref names are used so that a tag (or any other ref) with the same name never wins.
    /// </summary>
    public static ResolvedTarget ResolveTarget(RepoInfo repo, Git git, string name)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(name);

        // A name like "main~1" or "a..b" is not a branch name; without this check the revision
        // suffix would be evaluated ("refs/heads/main~1^{commit}" resolves to main's parent).
        if (name.Length > 0 && git.Run(repo.Root, "check-ref-format", HeadsPrefix + name).Success)
        {
            foreach (var refName in new[] { HeadsPrefix + name, OriginPrefix + name })
            {
                var result = git.Run(repo.Root, "rev-parse", "-q", "--verify", refName + "^{commit}");
                if (result.Success)
                {
                    return new ResolvedTarget(name, refName, result.Stdout.Trim());
                }

                ThrowIfUnexpected(result, "rev-parse");
            }
        }

        throw new ArvException(
            $"target branch '{name}' not found (looked for {HeadsPrefix}{name} and {OriginPrefix}{name}); pass --target.");
    }

    /// <summary>
    /// <c>git merge-base <paramref name="a"/> <paramref name="b"/></c>. The error for unrelated histories names
    /// both revisions with <c>refs/heads/</c> and <c>refs/remotes/origin/</c> stripped, so pass
    /// <c>refs/heads/&lt;branch&gt;</c> (or the branch name) and <see cref="ResolvedTarget.RefName"/>.
    /// </summary>
    public static string MergeBase(RepoInfo repo, Git git, string a, string b)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(a);
        ArgumentException.ThrowIfNullOrEmpty(b);

        var result = git.Run(repo.Root, "merge-base", a, b);
        if (result.Success)
        {
            return result.Stdout.Trim();
        }

        ThrowIfUnexpected(result, "merge-base");
        throw new ArvException($"branch '{Display(a)}' has no common ancestor with '{Display(b)}'.");
    }

    private static string Display(string revision) =>
        revision.StartsWith(HeadsPrefix, StringComparison.Ordinal) ? revision[HeadsPrefix.Length..]
        : revision.StartsWith(OriginPrefix, StringComparison.Ordinal) ? revision[OriginPrefix.Length..]
        : revision;

    /// <summary>Exit code 1 is the "no answer" outcome of the queries above; anything else is a real git failure.</summary>
    private static void ThrowIfUnexpected(GitResult result, string command)
    {
        if (result.ExitCode != 1)
        {
            var detail = result.Stderr.Trim();
            throw new ArvException(
                detail.Length == 0
                    ? $"git {command} failed with exit code {result.ExitCode}."
                    : $"git {command} failed: {detail}");
        }
    }
}
