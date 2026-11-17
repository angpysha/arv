namespace Arv.Core.Gate;

/// <summary>
/// The agent-hook chain (FR-010, FR-020…FR-025, plan.md "Ключові рішення" 1): analyse a shell
/// command or an edited path, decide only for the project's repository, and let everything else pass.
/// Expected failures (<see cref="ArvException"/>) become closed decisions; anything else escapes to
/// the CLI's catch-all, which denies as well.
/// </summary>
public static class GateHook
{
    /// <summary>
    /// Decision for a shell command (<c>command</c> or <c>input</c> of a hook payload). Without any
    /// gated action this returns <see cref="GateDecision.Pass"/> without running git (fast path).
    /// </summary>
    /// <param name="projectDirectory">The agent's project directory (<c>CLAUDE_PROJECT_DIR</c>, <c>COPILOT_PROJECT_DIR</c> or the hook's cwd).</param>
    /// <param name="cwd">Absolute directory the command starts in.</param>
    public static GateDecision EvaluateCommand(Git git, string projectDirectory, string cwd, string text, LexMode mode)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(text);

        IReadOnlyList<GatedAction> actions;
        try
        {
            actions = CommandAnalyzer.Analyze(text, cwd, dir => ReadAliases(git, dir), mode);
        }
        catch (ArvException ex)
        {
            return GateReasons.Failed(ex.Message);
        }

        foreach (var action in actions)
        {
            GateDecision decision;
            try
            {
                decision = Decide(git, projectDirectory, action);
            }
            catch (ArvException ex)
            {
                decision = GateReasons.Failed(ex.Message);
            }

            if (!decision.IsOpen)
            {
                return decision;
            }
        }

        return GateDecision.Pass;
    }

    /// <summary>Decision for a file an editing tool is about to change (FR-024).</summary>
    public static GateDecision EvaluatePath(Git git, string projectDirectory, string cwd, string path)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(path);

        try
        {
            var full = Path.GetFullPath(path, cwd);
            if (!LooksProtected(full))
            {
                return GateDecision.Pass; // Fast path: no git for ordinary files.
            }

            var existing = NearestExistingDirectory(Path.GetDirectoryName(full));
            if (existing is null)
            {
                return GateDecision.Pass;
            }

            var repo = ProjectScope.TryLocate(git, existing);
            if (repo is null || !InProject(git, projectDirectory, existing))
            {
                return GateDecision.Pass;
            }

            var relative = Path.GetRelativePath(repo.Root, full).Replace('\\', '/');
            if (!relative.StartsWith("../", StringComparison.Ordinal) && ProtectedPaths.IsProtectedRelativePath(relative))
            {
                return GateReasons.Protected(relative);
            }

            if (string.Equals(Path.GetFileName(full), "pre-push", PathComparison))
            {
                var hooks = git.Run(repo.Root, "rev-parse", "--path-format=absolute", "--git-path", "hooks");
                if (!hooks.Success)
                {
                    return GateReasons.Failed("cannot locate the git hooks directory");
                }

                var hooksDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(hooks.Stdout.Trim(), repo.Root));
                var parent = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(full) ?? string.Empty);
                if (string.Equals(hooksDir, parent, PathComparison))
                {
                    return GateReasons.Protected(full.Replace('\\', '/'));
                }
            }

            return GateDecision.Pass;
        }
        catch (ArvException ex)
        {
            return GateReasons.Failed(ex.Message);
        }
    }

    private static GateDecision Decide(Git git, string projectDirectory, GatedAction action)
    {
        switch (action)
        {
            case DirectoryAction d:
                return GateReasons.UnresolvedDirectory(d.Path); // The real target may be the project: fail closed (FR-021).
            case TamperAction t:
                return InProject(git, projectDirectory, t.Directory) ? GateReasons.Protected(t.Target) : GateDecision.Pass;
            case UnresolvableAction u:
                return InProject(git, projectDirectory, u.Directory) ? GateReasons.Unresolvable(u.Reason) : GateDecision.Pass;
        }

        if (!Directory.Exists(action.Directory))
        {
            return GateReasons.UnresolvedDirectory(action.Directory);
        }

        var repo = ProjectScope.TryLocate(git, action.Directory);
        if (repo is null || !InProject(git, projectDirectory, action.Directory))
        {
            return GateDecision.Pass; // Outside git, or a foreign repository (FR-022).
        }

        return GateEvaluator.Evaluate(repo, git, action);
    }

    private static bool InProject(Git git, string projectDirectory, string directory) =>
        Directory.Exists(projectDirectory)
        && Directory.Exists(directory)
        && ProjectScope.IsSameProject(git, projectDirectory, directory);

    /// <summary>Git aliases of the repository at <paramref name="directory"/> (none when it is not a repository).</summary>
    internal static IReadOnlyDictionary<string, string> ReadAliases(Git git, string directory)
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(directory))
        {
            return aliases;
        }

        var result = git.Run(directory, "config", "--get-regexp", @"^alias\.");
        if (!result.Success)
        {
            return aliases; // Exit 1: no aliases; outside a repository: global aliases only or none.
        }

        foreach (var line in result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var key = space < 0 ? line : line[..space];
            if (key.StartsWith("alias.", StringComparison.OrdinalIgnoreCase) && key.Length > "alias.".Length)
            {
                // git lowercases alias names in this output; a later definition overrides, as in git.
                aliases[key["alias.".Length..]] = space < 0 ? string.Empty : line[(space + 1)..];
            }
        }

        return aliases;
    }

    private static bool LooksProtected(string fullPath)
    {
        var p = fullPath.Replace('\\', '/');
        return p.Contains("/.claude/settings", StringComparison.OrdinalIgnoreCase)
            || p.Contains("/.github/hooks/", StringComparison.OrdinalIgnoreCase)
            || p.Contains("/.github/copilot/settings", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith("/pre-push", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NearestExistingDirectory(string? directory)
    {
        while (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return string.IsNullOrEmpty(directory) ? null : directory;
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
