namespace Arv.Core.Gate;

/// <summary>
/// arv's protected agent hook configuration (FR-024, FR-025). Comparisons ignore case: the default
/// file systems of macOS and Windows are case-insensitive, so <c>.Claude/Settings.json</c> is the same file.
/// </summary>
public static class ProtectedPaths
{
    private static readonly string[] ExactFiles =
    [
        ".claude/settings.json",
        ".claude/settings.local.json",
        ".github/copilot/settings.json",
        ".github/copilot/settings.local.json",
    ];

    private const string HooksDirectory = ".github/hooks";

    /// <summary>Text fragments of a shell command that touch the protected configuration (after <c>\</c> → <c>/</c>).</summary>
    private static readonly string[] Mentions =
    [
        ".claude/settings",
        ".github/hooks",
        ".github/copilot/settings",
        "hooks/pre-push",
        "disableAllHooks",
        "core.hooksPath",
    ];

    private static readonly string[] ReadOnlyPrograms = ["cat", "head", "tail", "less", "more", "grep", "rg", "ls", "wc"];

    private static readonly string[] ReadOnlyGitSubcommands = ["diff", "log", "show", "status", "blame"];

    /// <summary>
    /// Whether a repository-relative path (with <c>/</c> or <c>\</c>) is a protected file:
    /// <c>.claude/settings.json</c>, <c>.claude/settings.local.json</c>, anything under
    /// <c>.github/hooks/</c>, <c>.github/copilot/settings.json</c>, <c>.github/copilot/settings.local.json</c>.
    /// </summary>
    public static bool IsProtectedRelativePath(string repoRelativePathWithForwardSlashes)
    {
        ArgumentNullException.ThrowIfNull(repoRelativePathWithForwardSlashes);
        var path = repoRelativePathWithForwardSlashes.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        foreach (var file in ExactFiles)
        {
            if (string.Equals(path, file, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return string.Equals(path.TrimEnd('/'), HooksDirectory, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(HooksDirectory + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The first protected file or word that <paramref name="commandText"/> mentions, or <see langword="null"/>.
    /// A path mention is returned as written up to the end of the path (with <c>/</c> separators), e.g.
    /// <c>.claude/settings.local.json</c>; the words are returned in their canonical spelling
    /// (<c>disableAllHooks</c>, <c>core.hooksPath</c>).
    /// </summary>
    public static string? FindProtectedMention(string commandText)
    {
        ArgumentNullException.ThrowIfNull(commandText);
        var text = commandText.Replace('\\', '/');
        string? found = null;
        var foundAt = int.MaxValue;
        foreach (var mention in Mentions)
        {
            var at = text.IndexOf(mention, StringComparison.OrdinalIgnoreCase);
            if (at < 0 || at >= foundAt)
            {
                continue;
            }

            foundAt = at;
            if (mention.Contains('/', StringComparison.Ordinal))
            {
                var end = at + mention.Length;
                while (end < text.Length && IsPathChar(text[end]))
                {
                    end++;
                }

                found = text[at..end];
            }
            else
            {
                found = mention;
            }
        }

        return found;
    }

    /// <summary>
    /// Whether a simple command only reads files (FR-025): <c>cat</c>, <c>head</c>, <c>tail</c>,
    /// <c>less</c>, <c>more</c>, <c>grep</c>, <c>rg</c>, <c>ls</c>, <c>wc</c>, and
    /// <c>git diff|log|show|status|blame</c> (without <c>--output</c>). Leading <c>VAR=value</c> words
    /// are skipped. Redirections are not part of the words; callers check <see cref="SimpleCommand.OutputRedirects"/> separately.
    /// </summary>
    public static bool IsReadOnlyCommand(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var i = 0;
        while (i < words.Count && CommandAnalyzer.IsAssignment(words[i]))
        {
            i++;
        }

        if (i >= words.Count)
        {
            return true;
        }

        var program = CommandAnalyzer.ProgramName(words[i]);
        if (Array.IndexOf(ReadOnlyPrograms, program) >= 0)
        {
            // ripgrep's --pre runs a program for every file.
            return program != "rg" || !HasArgumentStartingWith(words, i + 1, "--pre");
        }

        if (program != "git")
        {
            return false;
        }

        i++;
        while (i < words.Count)
        {
            var w = words[i];
            if (w is "-C" or "-c")
            {
                i += 2;
            }
            else if (w.StartsWith('-'))
            {
                i++;
            }
            else
            {
                break;
            }
        }

        if (i >= words.Count)
        {
            return false;
        }

        foreach (var sub in ReadOnlyGitSubcommands)
        {
            if (string.Equals(words[i], sub, StringComparison.OrdinalIgnoreCase))
            {
                return !HasArgumentStartingWith(words, i + 1, "--output");
            }
        }

        return false;
    }

    private static bool HasArgumentStartingWith(IReadOnlyList<string> words, int from, string prefix)
    {
        for (var j = from; j < words.Count; j++)
        {
            if (words[j].StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPathChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/';
}
