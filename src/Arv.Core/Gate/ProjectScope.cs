namespace Arv.Core.Gate;

/// <summary>
/// Whether a directory belongs to the project's repository (R-SCOPE-1): work trees are one project
/// when they share the git common directory, so linked worktrees count and unrelated repos do not.
/// </summary>
public static class ProjectScope
{
    /// <summary>
    /// The work tree containing <paramref name="directory"/>; <c>null</c> when it does not exist, is
    /// outside a work tree or is a bare repository.
    /// </summary>
    /// <exception cref="ArvException">git itself cannot be found (never reported as "outside git").</exception>
    public static RepoInfo? TryLocate(Git git, string directory)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(directory);

        // Outside the try: a missing git must fail, not look like a directory outside git.
        _ = git.ExecutablePath;
        try
        {
            return RepoLocator.Locate(directory, git);
        }
        catch (ArvException)
        {
            return null;
        }
    }

    /// <summary>
    /// Absolute native path of the git common directory of <paramref name="repo"/>
    /// (<c>git rev-parse --path-format=absolute --git-common-dir</c>), without a trailing separator.
    /// </summary>
    /// <exception cref="ArvException">git fails.</exception>
    public static string CommonGitDir(Git git, RepoInfo repo)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(repo);

        var result = git.Run(repo.Root, "rev-parse", "--path-format=absolute", "--git-common-dir");
        var line = result.Stdout.Trim();
        if (!result.Success || line.Length == 0)
        {
            var detail = result.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            throw new ArvException(detail is null ? "cannot locate the git common directory." : "cannot locate the git common directory: " + detail);
        }

        // On Windows git prints C:/...; GetFullPath makes it native.
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(line, repo.Root));
    }

    /// <summary>
    /// True when both directories are inside work trees that share one git common directory; false
    /// when either is outside git. Paths compare case-insensitively on Windows and macOS, ordinally elsewhere.
    /// </summary>
    /// <exception cref="ArvException">git itself cannot be found or fails on a located work tree.</exception>
    public static bool IsSameProject(Git git, string projectDirectory, string targetDirectory)
    {
        ArgumentNullException.ThrowIfNull(git);

        var project = TryLocate(git, projectDirectory);
        if (project is null)
        {
            return false;
        }

        var target = TryLocate(git, targetDirectory);
        if (target is null)
        {
            return false;
        }

        return string.Equals(CommonGitDir(git, project), CommonGitDir(git, target), PathComparison);
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
