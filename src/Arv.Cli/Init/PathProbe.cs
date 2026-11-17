namespace Arv.Cli.Init;

/// <summary>
/// Looks for an executable in <c>PATH</c> (R-INIT-1) so <c>arv init</c> can warn when the agent hooks
/// would not find <c>arv</c>. On Windows the <c>PATHEXT</c> extensions are tried as well.
/// </summary>
public static class PathProbe
{
    private const string DefaultPathExt = ".EXE;.CMD;.BAT;.COM";

    /// <param name="name">Executable name without extension (e.g. <c>arv</c>).</param>
    /// <param name="environment">Environment lookup (<c>PATH</c>, <c>PATHEXT</c>); a seam for tests.</param>
    public static bool IsOnPath(string name, Func<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(environment);

        var path = environment("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var candidates = CandidateNames(name, environment);
        foreach (var rawDirectory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var directory = rawDirectory.Trim('"');
            if (directory.Length == 0)
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                string full;
                try
                {
                    full = Path.Combine(directory, candidate);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                // File.Exists is false for directories.
                if (File.Exists(full))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static List<string> CandidateNames(string name, Func<string, string?> environment)
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows())
        {
            names.Add(name);
            return names;
        }

        var pathExt = environment("PATHEXT");
        if (string.IsNullOrWhiteSpace(pathExt))
        {
            pathExt = DefaultPathExt;
        }

        // A name that already carries one of the extensions is tried as is.
        foreach (var extension in pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                names.Add(name);
                break;
            }
        }

        foreach (var extension in pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            names.Add(name + extension);
        }

        return names;
    }
}
