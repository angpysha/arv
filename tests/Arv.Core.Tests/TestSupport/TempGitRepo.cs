using System.Security.Cryptography;
using System.Text;
using Arv.Core;

namespace Arv.TestSupport;

/// <summary>
/// A throwaway git repository for tests (FR-031). Git calls made through this class ignore the
/// user's global and system git config. <see cref="Root"/> is the canonical path reported by git
/// (on macOS the temp directory is a symlink into <c>/private</c>), so it can be compared with
/// paths returned by arv directly.
/// </summary>
public sealed class TempGitRepo : IDisposable
{
    private readonly Git git;

    public TempGitRepo(bool withInitialCommit = false)
    {
        var tempBase = Path.Combine(Path.GetTempPath(), "arv-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempBase);

        var globalConfig = Path.Combine(tempBase, "gitconfig");
        File.WriteAllText(globalConfig, string.Empty);
        GitEnvironment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = globalConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        };
        git = new Git(environment: GitEnvironment);

        var initialRoot = Path.Combine(tempBase, "repo");
        Directory.CreateDirectory(initialRoot);
        RunGitIn(initialRoot, "-c", "init.defaultBranch=main", "init", "--quiet");
        RunGitIn(initialRoot, "config", "user.name", "arv tests");
        RunGitIn(initialRoot, "config", "user.email", "arv-tests@example.invalid");
        RunGitIn(initialRoot, "config", "commit.gpgsign", "false");
        RunGitIn(initialRoot, "config", "core.autocrlf", "false");

        Root = Path.GetFullPath(RunGitIn(initialRoot, "rev-parse", "--show-toplevel").Trim());
        BaseDirectory = Path.GetDirectoryName(Root)!;

        if (withInitialCommit)
        {
            WriteFile("README.md", "# temp\n");
            RunGit("add", "-A");
            RunGit("commit", "--quiet", "-m", "initial");
        }
    }

    /// <summary>Canonical absolute path of the work tree root.</summary>
    public string Root { get; }

    /// <summary>Canonical temp directory that contains <see cref="Root"/>; free space for siblings (worktrees, bare repos).</summary>
    public string BaseDirectory { get; }

    /// <summary>Environment applied to this class's git calls (isolated global/system config).</summary>
    public IReadOnlyDictionary<string, string> GitEnvironment { get; }

    /// <summary>Native absolute path for a <c>/</c>-separated path relative to <see cref="Root"/>.</summary>
    public string PathOf(string relative) =>
        Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string CreateDirectory(string relative)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(path);
        return path;
    }

    public string WriteFile(string relative, string content)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Runs git in <see cref="Root"/>; throws on a non-zero exit code; returns stdout.</summary>
    public string RunGit(params string[] args) => RunGitIn(Root, args);

    public string RunGitIn(string workingDirectory, params string[] args)
    {
        var result = git.Run(workingDirectory, args);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', args)} failed with {result.ExitCode}: {result.Stderr}");
        }

        return result.Stdout;
    }

    /// <summary>
    /// State of the work tree, index and refs outside <c>.arv/</c> (SC-007): status with untracked
    /// and ignored files, staged entries, refs, HEAD and a hash of every file.
    /// </summary>
    public string Snapshot()
    {
        var sb = new StringBuilder();

        sb.Append("# status\n");
        var status = RunGit("--no-optional-locks", "status", "--porcelain=v2", "--untracked-files=all", "--ignored");
        foreach (var line in status.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.Contains(" .arv/", StringComparison.Ordinal) && !line.EndsWith(" .arv", StringComparison.Ordinal))
            {
                sb.Append(line).Append('\n');
            }
        }

        sb.Append("# index\n").Append(RunGit("ls-files", "-s"));
        sb.Append("# refs\n").Append(RunGit("for-each-ref"));
        sb.Append("# HEAD\n").Append(File.ReadAllText(Path.Combine(Root, ".git", "HEAD")));

        sb.Append("# files\n");
        var files = Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(r => !r.StartsWith(".git/", StringComparison.Ordinal) && !r.StartsWith(".arv/", StringComparison.Ordinal))
            .OrderBy(r => r, StringComparer.Ordinal);
        foreach (var relative in files)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(PathOf(relative))));
            sb.Append(hash).Append(' ').Append(relative).Append('\n');
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!Directory.Exists(BaseDirectory))
                {
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(BaseDirectory, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(BaseDirectory, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
