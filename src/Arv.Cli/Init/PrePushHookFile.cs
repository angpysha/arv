using Arv.Core;

namespace Arv.Cli.Init;

/// <summary>
/// Installs the git <c>pre-push</c> hook (FR-031, contracts/hook-files.md). The hooks directory comes
/// from <c>git rev-parse --path-format=absolute --git-path hooks</c>, which honours
/// <c>core.hooksPath</c> and the common git directory of linked worktrees. A <c>pre-push</c> without
/// the <c># arv:pre-push</c> marker belongs to someone else and is never touched: it is
/// reported <c>unchanged</c> when it already calls <c>arv gate --pre-push</c>, otherwise init fails.
/// </summary>
public static class PrePushHookFile
{
    public const string FileName = "pre-push";

    /// <summary>A user-managed <c>pre-push</c> containing this call is accepted as integrated (left untouched).</summary>
    private const string ManualCall = "arv gate --pre-push";

    private const UnixFileMode ExecutableMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    public static InstallResult Install(RepoInfo repo, Git git)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var hooksDirectory = HooksDirectory(repo, git);
        var fullPath = Path.Combine(hooksDirectory, FileName);
        var display = InstallFiles.DisplayPath(repo.Root, fullPath);
        var existing = InstallFiles.Read(fullPath, display);

        if (existing is not null && !existing.Text.Contains(HookTemplates.PrePushMarker, StringComparison.Ordinal))
        {
            // The user already added the call by hand (the path the error below suggests): theirs, leave it as is.
            if (existing.Text.Contains(ManualCall, StringComparison.Ordinal))
            {
                return new InstallResult(display, InstallAction.Unchanged);
            }

            throw new ArvException(
                $"'{display}' already exists and was not installed by arv; add 'arv gate --pre-push \"$@\"' to it manually.");
        }

        var bytes = InstallFiles.Encode(HookTemplates.PrePushScript, bom: false);
        var result = InstallFiles.WriteIfChanged(fullPath, display, existing, bytes);

        if (!OperatingSystem.IsWindows())
        {
            result = EnsureExecutable(fullPath, display, result);
        }

        return result;
    }

    /// <summary>Absolute native path of the hooks directory.</summary>
    internal static string HooksDirectory(RepoInfo repo, Git git)
    {
        var output = git.Run(repo.Root, "rev-parse", "--path-format=absolute", "--git-path", "hooks");
        var path = output.Stdout.Trim();
        if (!output.Success || path.Length == 0)
        {
            throw new ArvException($"cannot locate the git hooks directory: {InstallFiles.TrimPeriod(output.Stderr)}.");
        }

        // git prints C:/… on Windows; GetFullPath normalises the separators.
        return Path.GetFullPath(path);
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static InstallResult EnsureExecutable(string fullPath, string display, InstallResult result)
    {
        try
        {
            var mode = File.GetUnixFileMode(fullPath);
            // Exactly 0755, independent of the umask the file was created with.
            if ((mode & (UnixFileMode)0x1FF) == ExecutableMode)
            {
                return result;
            }

            File.SetUnixFileMode(fullPath, ExecutableMode);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArvException($"cannot write '{display}': {InstallFiles.TrimPeriod(e.Message)}.", e);
        }

        return result.Action == InstallAction.Unchanged ? result with { Action = InstallAction.Updated } : result;
    }
}
