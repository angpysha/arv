using Arv.Core.Snapshots;

namespace Arv.Core.Gate;

/// <summary>
/// Trees as a commit would record them, compared without arv's own <c>.arv/</c> directory
/// (R-TREE-1, FR-011…FR-013). Every index operation runs on a <see cref="TempIndex"/>; the real
/// index is never written (a <c>write-tree</c> on it would rewrite its cache-tree).
/// </summary>
public static class TreeNormalizer
{
    private const string ArvDirectory = ".arv";

    /// <summary>
    /// Tree hash of <paramref name="treeish"/> without the top-level <c>.arv</c> entry. When the tree
    /// has no such entry, its own hash is returned without creating a temporary index.
    /// </summary>
    /// <param name="treeish">Any tree-ish git accepts (<c>HEAD</c>, a commit or tree sha).</param>
    /// <exception cref="ArvException">git cannot resolve or rewrite the tree.</exception>
    public static string WithoutArv(RepoInfo repo, Git git, string treeish)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(treeish);

        // The pathspec is relative to the working directory, so this must run from the root.
        var listed = git.Run(repo.Root, "ls-tree", treeish, "--", ArvDirectory);
        if (!listed.Success)
        {
            throw TempIndex.Failure($"cannot read tree '{treeish}'", listed.Stderr);
        }

        if (listed.Stdout.Trim().Length == 0)
        {
            var resolved = git.Run(repo.Root, "rev-parse", "--verify", "-q", treeish + "^{tree}");
            if (!resolved.Success)
            {
                throw TempIndex.Failure($"cannot read tree '{treeish}'", resolved.Stderr);
            }

            return resolved.Stdout.Trim();
        }

        using var index = TempIndex.Create(repo, git);
        var options = new GitRunOptions { Environment = index.Environment };

        var read = git.Run(repo.Root, options, "read-tree", treeish);
        if (!read.Success)
        {
            throw TempIndex.Failure($"cannot read tree '{treeish}'", read.Stderr);
        }

        var rm = git.Run(repo.Root, options, "rm", "--cached", "-r", "-q", "--ignore-unmatch", "--", ArvDirectory);
        if (!rm.Success)
        {
            throw TempIndex.Failure($"cannot normalize tree '{treeish}'", rm.Stderr);
        }

        return WriteTree(repo, git, options, $"cannot normalize tree '{treeish}'");
    }

    /// <summary>
    /// The tree a <c>git commit</c> would record after the preceding <c>git add</c> segments of the same
    /// command, without <c>.arv/</c>. A copy of the real index gets each replay as
    /// <c>git add &lt;Args…&gt;</c> run in <see cref="AddReplay.Directory"/> (relative paths resolve
    /// there), then <c>git add -u</c> when <paramref name="all"/> (<c>commit -a</c>), then <c>write-tree</c>.
    /// </summary>
    /// <param name="adds">
    /// Replays in command order. <see cref="AddReplay.Args"/> are the arguments after the <c>add</c>
    /// subcommand (git global options such as <c>-C</c> already folded into the directory). The caller
    /// must have rejected interactive forms (<c>-p</c>, <c>-i</c>, <c>-e</c>): they would wait for input.
    /// </param>
    /// <param name="all">The commit has <c>-a</c>/<c>--all</c>.</param>
    /// <exception cref="ArvException">A replay fails (as the real <c>git add</c> would) or the tree cannot be written.</exception>
    public static string PredictCommitTree(RepoInfo repo, Git git, IReadOnlyList<AddReplay> adds, bool all)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(adds);

        string tree;
        using (var index = TempIndex.Create(repo, git))
        {
            var options = new GitRunOptions { Environment = index.Environment };
            foreach (var replay in adds)
            {
                ArgumentNullException.ThrowIfNull(replay);
                var args = new string[replay.Args.Count + 1];
                args[0] = "add";
                for (var i = 0; i < replay.Args.Count; i++)
                {
                    args[i + 1] = replay.Args[i];
                }

                var add = git.Run(replay.Directory, options, args);
                if (!add.Success)
                {
                    throw TempIndex.Failure("cannot replay 'git add' to predict the commit", add.Stderr);
                }
            }

            if (all)
            {
                var update = git.Run(repo.Root, options, "add", "-u");
                if (!update.Success)
                {
                    throw TempIndex.Failure("cannot predict the 'git commit -a' tree", update.Stderr);
                }
            }

            tree = WriteTree(repo, git, options, "cannot predict the commit tree");
        }

        return WithoutArv(repo, git, tree);
    }

    /// <summary>
    /// Whether <paramref name="tree"/> brings only approved changes on top of <paramref name="from"/>
    /// (partial approval, owner decision 2026-12-14): every path where <paramref name="tree"/> differs from
    /// <paramref name="from"/> has exactly its content (or absence) in <paramref name="approved"/>.
    /// Paths left as in <paramref name="from"/> are allowed to differ from the approved tree, so a commit
    /// or push may carry a subset of the approved files. Equal to <paramref name="approved"/> is the full set.
    /// </summary>
    /// <remarks>All three must be tree hashes without <c>.arv/</c> (<see cref="WithoutArv"/>).</remarks>
    /// <exception cref="ArvException">git cannot compare the trees.</exception>
    public static bool HasOnlyApprovedChanges(RepoInfo repo, Git git, string tree, string from, string approved)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(tree);
        ArgumentException.ThrowIfNullOrEmpty(from);
        ArgumentException.ThrowIfNullOrEmpty(approved);

        if (string.Equals(tree, approved, StringComparison.Ordinal))
        {
            return true;
        }

        var changed = ChangedPaths(repo, git, from, tree);
        if (changed.Count == 0)
        {
            return true;
        }

        var unapproved = ChangedPaths(repo, git, tree, approved);
        return !changed.Overlaps(unapproved);
    }

    /// <summary>Paths (recursive, no rename detection) whose entries differ between two trees.</summary>
    private static HashSet<string> ChangedPaths(RepoInfo repo, Git git, string a, string b)
    {
        var diff = git.Run(repo.Root, "diff-tree", "-r", "-z", "--name-only", "--no-renames", a, b);
        if (!diff.Success)
        {
            throw new ArvException($"cannot compare trees '{a}' and '{b}': {diff.Stderr.Trim()}");
        }

        return new HashSet<string>(diff.Stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
    }

    private static string WriteTree(RepoInfo repo, Git git, GitRunOptions options, string what)
    {
        var written = git.Run(repo.Root, options, "write-tree");
        if (!written.Success)
        {
            throw TempIndex.Failure(what, written.Stderr);
        }

        return written.Stdout.Trim();
    }
}
