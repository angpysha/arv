namespace Arv.Core;

/// <summary>Finds the work tree that contains a directory, using a single <c>git rev-parse</c> call (FR-012, FR-013).</summary>
public static class RepoLocator
{
    public const string NotInWorkTree = "not inside a git work tree.";
    public const string BareNotSupported = "bare repositories are not supported.";

    public static RepoInfo Locate(string workingDirectory, Git git)
    {
        ArgumentNullException.ThrowIfNull(git);

        // Resolve git first so a missing executable is reported as such, whatever the directory.
        _ = git.ExecutablePath;
        if (!Directory.Exists(workingDirectory))
        {
            throw new ArvException(NotInWorkTree);
        }

        // Arguments are answered in order; --show-toplevel fails (after the others are printed)
        // inside a git directory and in a bare repository, so its line may be missing.
        var result = git.Run(
            workingDirectory,
            "rev-parse", "--is-bare-repository", "--is-inside-git-dir", "--absolute-git-dir", "--show-toplevel");
        var lines = result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length >= 1 && lines[0] == "true")
        {
            throw new ArvException(BareNotSupported);
        }

        if (lines.Length < 3)
        {
            throw new ArvException(NotInWorkTree);
        }

        var gitDir = Native(workingDirectory, lines[2]);
        if (result.Success && lines.Length >= 4)
        {
            return new RepoInfo(Native(workingDirectory, lines[3]), gitDir);
        }

        if (lines[1] == "true")
        {
            var root = RootFromGitDir(gitDir);
            if (root is not null)
            {
                return new RepoInfo(root, gitDir);
            }
        }

        throw new ArvException(NotInWorkTree);
    }

    /// <summary>Work tree of a git directory when the caller stands inside it (e.g. <c>.git/objects</c>).</summary>
    private static string? RootFromGitDir(string gitDir)
    {
        if (string.Equals(Path.GetFileName(gitDir), ".git", StringComparison.Ordinal))
        {
            return Path.GetDirectoryName(gitDir);
        }

        // Administrative directory of a linked worktree: .git/worktrees/<name>/gitdir → <worktree>/.git
        var pointer = Path.Combine(gitDir, "gitdir");
        if (File.Exists(pointer))
        {
            var dotGit = File.ReadAllText(pointer).Trim();
            if (dotGit.Length > 0)
            {
                return Path.GetDirectoryName(Path.GetFullPath(dotGit, gitDir));
            }
        }

        return null;
    }

    private static string Native(string workingDirectory, string gitPath) =>
        Path.GetFullPath(gitPath, Path.GetFullPath(workingDirectory));
}
