namespace Arv.Core.Snapshots;

/// <summary>
/// A throwaway git index in the system temp directory (R-SNAP-1, R-SNAP-2), seeded from the work
/// tree's real index so force-added, skip-worktree and mode bits survive. The real index is never
/// written. <see cref="Dispose"/> deletes the file and its <c>.lock</c>.
/// </summary>
internal sealed class TempIndex : IDisposable
{
    private const int DeleteAttempts = 3;

    private TempIndex(string path)
    {
        Path = path;
        Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GIT_INDEX_FILE"] = path };
    }

    /// <summary>Absolute native path of the temp index (may not exist yet when seeded empty).</summary>
    public string Path { get; }

    /// <summary>Environment for git calls that must use this index.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; }

    /// <summary>
    /// Creates a temp index for <paramref name="repo"/>: a byte copy of the real index; without one,
    /// <c>read-tree HEAD</c>; in a repository without commits, an empty index.
    /// </summary>
    public static TempIndex Create(RepoInfo repo, Git git)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var index = new TempIndex(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "arv-index-" + Guid.NewGuid().ToString("N")));
        try
        {
            index.Seed(repo, git);
            return index;
        }
        catch
        {
            index.Dispose();
            throw;
        }
    }

    private void Seed(RepoInfo repo, Git git)
    {
        var located = git.Run(repo.Root, "rev-parse", "--path-format=absolute", "--git-path", "index");
        if (!located.Success)
        {
            throw Failure("cannot locate the git index", located.Stderr);
        }

        // On Windows git prints C:/... which .NET accepts; GetFullPath makes it native.
        var realIndex = System.IO.Path.GetFullPath(located.Stdout.Trim());
        if (File.Exists(realIndex))
        {
            File.Copy(realIndex, Path, overwrite: false);

            // Git's racy-clean check compares file mtimes with the index's own mtime; a copy that
            // looked newer than the real index could make a just-modified file look unchanged.
            File.SetLastWriteTimeUtc(Path, File.GetLastWriteTimeUtc(realIndex));
            return;
        }

        var head = git.Run(repo.Root, "rev-parse", "-q", "--verify", "HEAD^{tree}");
        if (!head.Success)
        {
            return; // No commits yet: start from an empty index (git treats a missing file as empty).
        }

        var readTree = git.Run(repo.Root, new GitRunOptions { Environment = Environment }, "read-tree", "HEAD");
        if (!readTree.Success)
        {
            throw Failure("cannot seed the temporary index", readTree.Stderr);
        }
    }

    /// <summary>
    /// <c>{what}: {line}</c>, where line is the first <c>error:</c>/<c>fatal:</c> line of stderr, else
    /// its first non-empty line; warnings (e.g. autocrlf on Windows) can precede the actual error.
    /// </summary>
    internal static ArvException Failure(string what, string stderr)
    {
        var lines = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = Array.Find(lines, l => l.StartsWith("error:", StringComparison.Ordinal) || l.StartsWith("fatal:", StringComparison.Ordinal))
            ?? lines.FirstOrDefault();
        return new ArvException(line is null ? what + "." : what + ": " + line);
    }

    public void Dispose()
    {
        Delete(Path);
        Delete(Path + ".lock");
    }

    private static void Delete(string path)
    {
        for (var attempt = 1; attempt <= DeleteAttempts; attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException) when (attempt < DeleteAttempts)
            {
                // Windows: the file may be briefly held by an antivirus scanner or a dying git.
                Thread.Sleep(50 * attempt);
            }
            catch (IOException)
            {
                return; // Never mask the caller's outcome with a cleanup failure.
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
