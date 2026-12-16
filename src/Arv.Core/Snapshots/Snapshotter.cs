namespace Arv.Core.Snapshots;

/// <summary>
/// Snapshots of the work tree as git objects, without touching the user's index, work tree or refs
/// (FR-005, R-SNAP-1…5). Everything goes through a <see cref="TempIndex"/>; <c>.arv/</c> is excluded.
/// </summary>
public static class Snapshotter
{
    private const string ArvDirectory = ".arv";

    private static readonly IReadOnlyDictionary<string, string?> SnapshotIdentity =
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_AUTHOR_NAME"] = "arv",
            ["GIT_AUTHOR_EMAIL"] = "arv@localhost",
            ["GIT_COMMITTER_NAME"] = "arv",
            ["GIT_COMMITTER_EMAIL"] = "arv@localhost",
        };

    /// <summary>
    /// Tree hash of the current work tree as <c>git add -A</c> would stage it (honoring
    /// <c>.gitignore</c>, keeping force-added files), minus <c>.arv/</c>. Writes only tree and blob
    /// objects; the same file state always gives the same hash.
    /// </summary>
    /// <exception cref="ArvException">The work tree cannot be staged (e.g. a nested repository without commits).</exception>
    public static string ComputeTree(RepoInfo repo, Git git)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        using var index = TempIndex.Create(repo, git);
        var options = new GitRunOptions { Environment = index.Environment };

        // git refuses an exclude pathspec that names an ignored path ("paths are ignored", exit 1),
        // so when .gitignore already covers .arv/ the plain add is used: it skips .arv/ by itself.
        var arvIgnored = git.Run(repo.Root, options, "check-ignore", "-q", "--", ArvDirectory).ExitCode == 0;
        var add = arvIgnored
            ? RunWritingObjects(git, repo.Root, options, "add", "-A", "--", ".")
            : RunWritingObjects(git, repo.Root, options, "add", "-A", "--", ".", ":(exclude)" + ArvDirectory);
        if (!add.Success)
        {
            throw TempIndex.Failure("cannot snapshot the work tree", add.Stderr);
        }

        // The seeded index may already hold .arv/ entries (if .arv was ever committed); the
        // exclude pathspec above does not remove them (R-SNAP-3).
        var rm = git.Run(repo.Root, options, "rm", "--cached", "-r", "-q", "--ignore-unmatch", "--", ArvDirectory);
        if (!rm.Success)
        {
            throw TempIndex.Failure("cannot snapshot the work tree", rm.Stderr);
        }

        var tree = RunWritingObjects(git, repo.Root, options, "write-tree");
        if (!tree.Success)
        {
            throw TempIndex.Failure("cannot snapshot the work tree", tree.Stderr);
        }

        return tree.Stdout.Trim();
    }

    /// <summary>
    /// Creates an unsigned commit of <paramref name="tree"/> with parent <paramref name="parentSha"/>
    /// under the fixed identity <c>arv &lt;arv@localhost&gt;</c> (R-SNAP-4); returns its sha. No ref is created.
    /// </summary>
    public static string CreateCommit(RepoInfo repo, Git git, string tree, string parentSha, string message)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var result = RunWritingObjects(
            git,
            repo.Root,
            new GitRunOptions { Environment = SnapshotIdentity },
            "commit-tree", "--no-gpg-sign", tree, "-p", parentSha, "-m", message);
        if (!result.Success)
        {
            throw TempIndex.Failure("cannot create the snapshot commit", result.Stderr);
        }

        return result.Stdout.Trim();
    }

    private const int ObjectWriteAttempts = 5;

    /// <summary>
    /// Runs a git command that writes loose objects, retrying when another process was writing the
    /// same object at the same moment. Parallel <c>arv submit</c>/<c>arv gate</c> runs on one state
    /// produce identical objects; on Windows the second writer's rename onto the file the first one
    /// still holds fails with "unable to write file .git/objects/…: Permission denied". On the retry
    /// git finds the object already present and skips the write. The commands are idempotent.
    /// </summary>
    private static GitResult RunWritingObjects(Git git, string workingDirectory, GitRunOptions options, params string[] args)
    {
        var result = git.Run(workingDirectory, options, args);
        for (var attempt = 1; attempt < ObjectWriteAttempts && !result.Success && IsConcurrentObjectWriteFailure(result.Stderr); attempt++)
        {
            Thread.Sleep(TimeSpan.FromMilliseconds(20 * attempt));
            result = git.Run(workingDirectory, options, args);
        }

        return result;
    }

    /// <summary>True when git failed to store a loose object because the file was busy or not writable.</summary>
    internal static bool IsConcurrentObjectWriteFailure(string stderr)
    {
        ArgumentNullException.ThrowIfNull(stderr);
        return stderr.Contains("insufficient permission for adding an object", StringComparison.Ordinal)
            || (stderr.Contains("objects", StringComparison.Ordinal)
                && (stderr.Contains("unable to write file", StringComparison.Ordinal)
                    || stderr.Contains("unable to write loose object file", StringComparison.Ordinal)));
    }
}
