using System.Text;

namespace Arv.Core.Gate;

/// <summary>
/// Finds the actions the gate must decide on in an agent's shell command (FR-013…FR-021, FR-025, R-LEX-1).
/// Pure text analysis: it never runs git (aliases come from the caller's resolver) and never touches the
/// file system (directory existence is checked by the evaluator).
/// </summary>
public static class CommandAnalyzer
{
    private const int MaxDepth = 8;
    private const int MaxAliasExpansions = 16;
    private const int MaxSegmentLength = 80;

    private static readonly HashSet<string> KnownGitSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "add", "am", "annotate", "apply", "archive", "backfill", "bisect", "blame", "branch", "bugreport", "bundle",
        "cat-file", "check-attr", "check-ignore", "check-mailmap", "check-ref-format", "checkout", "checkout-index",
        "cherry", "cherry-pick", "citool", "clean", "clone", "column", "commit", "commit-graph", "commit-tree",
        "config", "count-objects", "credential", "describe", "diagnose", "diff", "diff-files", "diff-index",
        "diff-tree", "difftool", "fast-export", "fast-import", "fetch", "fetch-pack", "filter-branch",
        "fmt-merge-msg", "for-each-ref", "for-each-repo", "format-patch", "fsck", "gc", "get-tar-commit-id", "grep",
        "gui", "hash-object", "help", "hook", "index-pack", "init", "instaweb", "interpret-trailers", "log",
        "ls-files", "ls-remote", "ls-tree", "maintenance", "merge", "merge-base", "merge-file", "merge-index",
        "merge-tree", "mergetool", "mktag", "mktree", "multi-pack-index", "mv", "name-rev", "notes",
        "pack-objects", "pack-refs", "prune", "prune-packed", "pull", "push", "range-diff", "read-tree", "rebase",
        "reflog", "refs", "remote", "repack", "replace", "replay", "request-pull", "rerere", "reset", "restore",
        "rev-list", "rev-parse", "revert", "rm", "send-email", "shortlog", "show", "show-branch", "show-index",
        "show-ref", "sparse-checkout", "stage", "stash", "status", "stripspace", "submodule", "switch",
        "symbolic-ref", "tag", "unpack-file", "unpack-objects", "update-index", "update-ref", "update-server-info",
        "var", "verify-commit", "verify-pack", "verify-tag", "version", "whatchanged", "worktree", "write-tree",
    };

    private static readonly HashSet<string> GitFlags = new(StringComparer.Ordinal)
    {
        "-p", "-P", "--paginate", "--no-pager", "--bare", "--no-replace-objects", "--literal-pathspecs",
        "--glob-pathspecs", "--noglob-pathspecs", "--icase-pathspecs", "--no-optional-locks", "--no-lazy-fetch",
        "--no-advice",
    };


    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "&", "!", "{", "}", "then", "do", "else", "elif", "if", "while", "until", "fi", "done", "esac", "nohup",
        "builtin", "true", "false", ":",
    };

    private static readonly HashSet<string> PosixShells = new(StringComparer.Ordinal)
    {
        "bash", "sh", "zsh", "dash", "ksh", "ash", "mksh",
    };

    private static readonly string[] CommitLongNoValue =
    [
        "all", "dry-run", "patch", "interactive", "only", "include", "pathspec-file-nul", "quiet", "verbose",
        "amend", "no-edit", "edit", "signoff", "no-signoff", "no-verify", "verify", "allow-empty",
        "allow-empty-message", "reset-author", "short", "branch", "porcelain", "long", "null", "status",
        "no-status", "no-post-rewrite", "no-gpg-sign", "ahead-behind", "no-ahead-behind", "gpg-sign",
        "untracked-files",
    ];

    private static readonly string[] CommitLongWithValue =
    [
        "message", "file", "reuse-message", "reedit-message", "author", "date", "fixup", "squash", "template",
        "cleanup", "trailer", "pathspec-from-file",
    ];

    private static readonly string[] CommitPathLimiting = ["patch", "interactive", "only", "include", "pathspec-from-file"];

    private static readonly string[] PushAllowed =
        ["set-upstream", "force", "force-with-lease", "no-verify", "dry-run", "quiet", "verbose", "progress"];

    private static readonly string[] PushOther =
    [
        "all", "branches", "mirror", "tags", "follow-tags", "no-follow-tags", "delete", "prune", "repo",
        "receive-pack", "exec", "push-option", "signed", "no-signed", "atomic", "no-atomic", "force-if-includes",
        "no-force-if-includes", "recurse-submodules", "no-recurse-submodules", "thin", "no-thin", "ipv4", "ipv6",
        "porcelain", "no-force-with-lease", "verify", "no-progress", "no-verbose", "no-quiet", "no-dry-run",
        "no-force", "no-set-upstream", "no-tags",
    ];

    private static readonly string[] AddLong =
    [
        "dry-run", "verbose", "force", "interactive", "patch", "edit", "update", "all", "no-all", "ignore-removal",
        "no-ignore-removal", "intent-to-add", "refresh", "ignore-errors", "ignore-missing", "sparse", "renormalize",
        "chmod", "pathspec-from-file", "pathspec-file-nul", "no-warn-embedded-repo",
    ];

    private static readonly HashSet<string> GhPrValueFlags = new(StringComparer.Ordinal)
    {
        "-t", "--title", "-b", "--body", "-F", "--body-file", "-B", "--base", "-a", "--assignee", "-l", "--label",
        "-m", "--milestone", "-p", "--project", "-r", "--reviewer", "-T", "--template", "-R", "--repo", "--recover",
    };

    private static readonly HashSet<string> HubPrValueFlags = new(StringComparer.Ordinal)
    {
        "-b", "--base", "-m", "--message", "-F", "--file", "-a", "--assign", "-M", "--milestone", "-l", "--labels",
        "-r", "--reviewer", "-i", "--issue",
    };

    /// <summary>
    /// Returns the gated actions of <paramref name="text"/> in order (a <see cref="TamperAction"/>, if any, first).
    /// An empty list means the command can run without any gate check (FR-010 fast path).
    /// </summary>
    /// <param name="text">The shell command as the agent's tool received it (POSIX quoting).</param>
    /// <param name="cwd">Absolute native directory the command starts in.</param>
    /// <param name="aliasResolver">
    /// Returns the git aliases (name → value) of the repository at a directory; called only for a git
    /// subcommand that is not a known built-in. <see langword="null"/>: no aliases.
    /// </param>
    public static IReadOnlyList<GatedAction> Analyze(
        string text,
        string cwd,
        Func<string, IReadOnlyDictionary<string, string>>? aliasResolver) =>
        Analyze(text, cwd, aliasResolver, LexMode.Posix);

    /// <summary>
    /// <see cref="Analyze(string, string, Func{string, IReadOnlyDictionary{string, string}}?)"/> with the
    /// top-level quoting rules given (<see cref="LexMode.PowerShell"/> for a PowerShell tool).
    /// </summary>
    public static IReadOnlyList<GatedAction> Analyze(
        string text,
        string cwd,
        Func<string, IReadOnlyDictionary<string, string>>? aliasResolver,
        LexMode mode)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(cwd);
        var lex = ShellLexer.Lex(text, mode);
        var analysis = Run(text, cwd, aliasResolver, mode, lex, gitEnvironmentChanged: false);
        if (analysis.GitEnvironmentChanged)
        {
            // A GIT_… variable set anywhere in the text (even in a nested shell after the action) applies
            // to every gated git action of the text.
            analysis = Run(text, cwd, aliasResolver, mode, lex, gitEnvironmentChanged: true);
        }

        return analysis.Actions;
    }

    private static Analysis Run(
        string text,
        string cwd,
        Func<string, IReadOnlyDictionary<string, string>>? aliasResolver,
        LexMode mode,
        LexResult lex,
        bool gitEnvironmentChanged)
    {
        var analysis = new Analysis(aliasResolver) { GitEnvironmentChanged = gitEnvironmentChanged };
        var mention = ProtectedPaths.FindProtectedMention(text);
        if (mention is not null && (lex.Unresolvable is not null || lex.Commands.Any(WritesOrRunsSomething)))
        {
            analysis.Actions.Add(new TamperAction(cwd, mention));
        }

        analysis.RunLexed(lex, new Dir(cwd, null), mode, text, depth: 0);
        return analysis;
    }

    /// <summary>Whether <paramref name="word"/> is a <c>NAME=value</c> assignment.</summary>
    internal static bool IsAssignment(string word)
    {
        var eq = word.IndexOf('=', StringComparison.Ordinal);
        if (eq <= 0 || !(char.IsAsciiLetter(word[0]) || word[0] == '_'))
        {
            return false;
        }

        for (var k = 1; k < eq; k++)
        {
            var c = word[k];
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_' || (c == '+' && k == eq - 1)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The program of a command word: the base name after the last <c>/</c> or <c>\</c> (on every OS),
    /// lower-cased, without <c>.exe</c>, <c>.cmd</c>, <c>.bat</c> or <c>.com</c>.
    /// </summary>
    internal static string ProgramName(string word)
    {
        var cut = Math.Max(word.LastIndexOf('/'), word.LastIndexOf('\\'));
        var name = (cut >= 0 ? word[(cut + 1)..] : word).ToLowerInvariant();
        foreach (var ext in (string[])[".exe", ".cmd", ".bat", ".com"])
        {
            if (name.Length > ext.Length && name.EndsWith(ext, StringComparison.Ordinal))
            {
                return name[..^ext.Length];
            }
        }

        return name;
    }

    /// <summary>
    /// FR-020: whether the text (lower-cased, without quotes, <c>\</c>, backticks and <c>^</c>) contains
    /// <c>git</c>, <c>gh</c> or <c>hub</c> and also <c>commit</c>, <c>push</c> or <c>pr</c>.
    /// </summary>
    internal static bool MentionsGatedWords(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is not ('\'' or '"' or '\\' or '`' or '^'))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        var s = sb.ToString();
        var tool = s.Contains("git", StringComparison.Ordinal) || s.Contains("gh", StringComparison.Ordinal)
            || s.Contains("hub", StringComparison.Ordinal);
        return tool && (s.Contains("commit", StringComparison.Ordinal) || s.Contains("push", StringComparison.Ordinal)
            || s.Contains("pr", StringComparison.Ordinal));
    }

    private static bool WritesOrRunsSomething(SimpleCommand command)
    {
        if (!ProtectedPaths.IsReadOnlyCommand(command.Words))
        {
            return true;
        }

        foreach (var target in command.OutputRedirects)
        {
            if (ProtectedPaths.FindProtectedMention(target) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Resolves a long option by exact name or unique prefix, as git's option parser does.</summary>
    private static string? ResolveLong(string name, string[] first, string[]? second = null)
    {
        if (Array.IndexOf(first, name) >= 0 || (second is not null && Array.IndexOf(second, name) >= 0))
        {
            return name;
        }

        if (name.Length == 0)
        {
            return null;
        }

        string? match = null;
        foreach (var candidate in second is null ? first : [.. first, .. second])
        {
            if (candidate.StartsWith(name, StringComparison.Ordinal))
            {
                if (match is not null)
                {
                    return null;
                }

                match = candidate;
            }
        }

        return match;
    }

    private static string Shorten(string raw) =>
        raw.Length <= MaxSegmentLength ? raw : string.Concat(raw.AsSpan(0, MaxSegmentLength - 1), "…");

    private static string PosixQuote(string word) =>
        word.Length > 0 && word.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/' or '=' or ':' or ',' or '+')
            ? word
            : "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static string JoinRest(IReadOnlyList<string> words, int from, LexMode target)
    {
        var sb = new StringBuilder();
        for (var k = from; k < words.Count; k++)
        {
            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            var w = words[k];
            var needsQuotes = words.Count - from > 1 && (w.Length == 0 || w.Any(char.IsWhiteSpace));
            if (!needsQuotes)
            {
                sb.Append(w);
            }
            else if (target == LexMode.PowerShell)
            {
                sb.Append('\'').Append(w.Replace("'", "''", StringComparison.Ordinal)).Append('\'');
            }
            else
            {
                sb.Append('"').Append(w).Append('"');
            }
        }

        return sb.ToString();
    }

    /// <summary>The directory a command runs in: known, or unknown after an unresolvable <c>cd</c>/<c>-C</c>.</summary>
    /// <param name="Known">The current directory, or the last known one when <paramref name="Unknown"/> is set.</param>
    /// <param name="Unknown">The unresolvable path as written; <see langword="null"/> when the directory is known.</param>
    private readonly record struct Dir(string Known, string? Unknown)
    {
        public bool IsKnown => Unknown is null;

        public Dir Change(string literal)
        {
            if (literal.Length == 0 || literal[0] == '~' || literal == "-"
                || literal.AsSpan().IndexOfAny("$%`*?") >= 0)
            {
                return this with { Unknown = literal.Length == 0 ? "~" : literal };
            }

            if (Path.IsPathRooted(literal) && !Path.IsPathFullyQualified(literal))
            {
                // Drive-relative (C:dir) or root-relative (\dir) Windows paths depend on other state.
                return this with { Unknown = literal };
            }

            if (!IsKnown && !Path.IsPathFullyQualified(literal))
            {
                return this;
            }

            try
            {
                var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(Known, literal)));
                return new Dir(full, null);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return this with { Unknown = literal };
            }
        }
    }

    private enum Kind
    {
        /// <summary>May change files: blocks a later commit.</summary>
        Other,

        /// <summary>Cannot change files (<c>cd</c>, <c>git status|diff|log|show</c>, bare assignments).</summary>
        Benign,

        /// <summary>A <c>git add</c> to replay.</summary>
        Add,

        /// <summary><c>git add -p/-i/-e</c>.</summary>
        InteractiveAdd,

        /// <summary><c>git add -n</c>: changes nothing.</summary>
        Ignored,

        /// <summary>A wrapper whose inner commands were analysed and recorded themselves.</summary>
        Wrapper,
    }

    private readonly record struct Outcome(Kind Kind, AddReplay? Add = null, string? Token = null)
    {
        public static readonly Outcome Other = new(Kind.Other);
        public static readonly Outcome Benign = new(Kind.Benign);
        public static readonly Outcome Wrapper = new(Kind.Wrapper);
    }

    private sealed class Analysis(Func<string, IReadOnlyDictionary<string, string>>? aliasResolver)
    {
        private readonly Dictionary<string, Dictionary<string, string>?> _aliasCache = new(StringComparer.Ordinal);
        private readonly List<AddReplay> _adds = [];
        private string? _blocking;
        private string? _interactiveAdd;

        public List<GatedAction> Actions { get; } = [];

        /// <summary>The text sets a <c>GIT_…</c> variable for later commands (see <see cref="SetsGitVariable"/>).</summary>
        public bool GitEnvironmentChanged { get; set; }

        public void RunText(string text, LexMode mode, Dir start, string context, int depth)
        {
            if (depth > MaxDepth)
            {
                Unresolvable(start, "eval", context);
                return;
            }

            RunLexed(ShellLexer.Lex(text, mode), start, mode, context, depth);
        }

        public void RunLexed(LexResult lex, Dir start, LexMode mode, string context, int depth)
        {
            if (lex.Unresolvable is not null)
            {
                Unresolvable(start, lex.Unresolvable, context);
                return;
            }

            if (lex.Commands.Any(c => SetsGitVariable(c.Words)))
            {
                GitEnvironmentChanged = true;
            }

            var dirs = new Dictionary<string, Dir>(StringComparer.Ordinal) { [string.Empty] = start };
            var previousSeparator = string.Empty;
            foreach (var command in lex.Commands)
            {
                var dir = start;
                for (var n = command.Subshells.Count; n >= 0; n--)
                {
                    if (dirs.TryGetValue(ScopeKey(command.Subshells, n), out var found))
                    {
                        dir = found;
                        break;
                    }
                }

                var after = RunCommand(command, dir, mode, context, depth);

                // In POSIX shells a command in a pipeline or in the background runs in a subshell:
                // its `cd` does not reach the next command.
                if (mode == LexMode.Posix && (command.Separator is "&" or "|" || previousSeparator == "|"))
                {
                    after = dir;
                }

                dirs[ScopeKey(command.Subshells, command.Subshells.Count)] = after;
                previousSeparator = command.Separator;
            }
        }

        /// <summary>
        /// <c>export GIT_…</c>, <c>declare/typeset -x GIT_…</c>, a bare <c>GIT_…=</c>, cmd <c>set GIT_…</c> or
        /// PowerShell <c>$env:GIT_… =</c>: the git environment of later commands is not the hook's.
        /// </summary>
        private static bool SetsGitVariable(IReadOnlyList<string> words)
        {
            if (words.Count == 0)
            {
                return false;
            }

            if (words[0].StartsWith("$env:GIT_", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (words.All(IsAssignment))
            {
                return words.Any(w => IsGitVariable(w[..w.IndexOf('=', StringComparison.Ordinal)].TrimEnd('+')));
            }

            var program = ProgramName(words[0]);
            if (program is not ("export" or "declare" or "typeset" or "set" or "setx"))
            {
                return false;
            }

            return words.Skip(1).Any(w => IsGitVariable(w.TrimStart('"')));
        }

        private static bool IsGitVariable(string nameOrAssignment) =>
            nameOrAssignment.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase);

        private static bool HasVariable(string word, LexMode mode) =>
            word.Contains('$', StringComparison.Ordinal) || (mode == LexMode.Cmd && word.Contains('%', StringComparison.Ordinal));

        private static bool IsNullDevice(string target) =>
            target is "/dev/null" || target.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || target.Equals("$null", StringComparison.OrdinalIgnoreCase);

        private static string ScopeKey(IReadOnlyList<int> subshells, int count) =>
            string.Join('/', subshells.Take(count));

        private void Unresolvable(Dir dir, string reason, string context)
        {
            if (MentionsGatedWords(context))
            {
                Actions.Add(new UnresolvableAction(dir.Known, reason));
            }
        }

        private void Record(Outcome outcome, SimpleCommand command)
        {
            var kind = outcome.Kind;
            if (kind == Kind.Benign && command.OutputRedirects.Any(t => !IsNullDevice(t)))
            {
                // `git status > file` writes a file.
                kind = Kind.Other;
            }

            switch (kind)
            {
                case Kind.Add:
                    _adds.Add(outcome.Add!);
                    break;
                case Kind.InteractiveAdd:
                    _interactiveAdd ??= outcome.Token;
                    break;
                case Kind.Other:
                    _blocking ??= Shorten(command.Raw);
                    break;
            }
        }

        private Dir RunCommand(SimpleCommand command, Dir dir, LexMode mode, string context, int depth)
        {
            var words = command.Words.ToList();
            var local = dir;
            var gitDirOverride = false;
            var viaXargs = false;
            var callOperator = false;
            var i = 0;
            while (true)
            {
                if (i >= words.Count)
                {
                    // Only assignments, keywords or prefixes: nothing runs that could change files.
                    Record(Outcome.Benign, command);
                    return dir;
                }

                var w = words[i];
                if (mode == LexMode.PowerShell && w.StartsWith('$') && SkipPowerShellAssignment(words, ref i))
                {
                    continue;
                }

                if (IsAssignment(w))
                {
                    var name = w[..w.IndexOf('=', StringComparison.Ordinal)].TrimEnd('+');
                    gitDirOverride |= IsGitVariable(name);
                    i++;
                    continue;
                }

                var prefix = ProgramName(w);
                if (Keywords.Contains(prefix))
                {
                    callOperator |= prefix == "&";
                    i++;
                    continue;
                }

                var before = i;
                switch (prefix)
                {
                    case "time":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            i += words[i] is "-f" or "-o" or "--format" or "--output" ? 2 : 1;
                        }

                        break;
                    case "command":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            if (words[i] is "-v" or "-V")
                            {
                                Record(Outcome.Benign, command);
                                return dir;
                            }

                            i++;
                        }

                        break;
                    case "exec":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            i += words[i] == "-a" ? 2 : 1;
                        }

                        break;
                    case "env":
                        i = SkipEnv(words, i + 1, ref local);
                        break;
                    case "sudo" or "doas":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            if (words[i] == "--")
                            {
                                i++;
                                break;
                            }

                            i += words[i] is "-u" or "-g" or "-h" or "-p" or "-C" or "-D" or "-r" or "-t" or "-T" or "-U" or "-R" ? 2 : 1;
                        }

                        break;
                    case "nice":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            i += words[i] == "-n" ? 2 : 1;
                        }

                        break;
                    case "timeout":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            i += words[i] is "-s" or "-k" or "--signal" or "--kill-after" ? 2 : 1;
                        }

                        i++; // the duration
                        break;
                    case "xargs":
                        viaXargs = true;
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            if (words[i] == "--")
                            {
                                i++;
                                break;
                            }

                            i += words[i] is "-I" or "-L" or "-n" or "-P" or "-s" or "-d" or "-E" or "-a" ? 2 : 1;
                        }

                        break;
                    case "stdbuf":
                        i++;
                        while (i < words.Count && words[i].StartsWith('-'))
                        {
                            i += words[i] is "-o" or "-e" or "-i" ? 2 : 1;
                        }

                        break;
                }

                if (i == before)
                {
                    break;
                }
            }

            var programWord = words[i];
            var program = ProgramName(programWord);
            var args = words.GetRange(i + 1, words.Count - i - 1);
            if (mode == LexMode.PowerShell && programWord.StartsWith('$') && !callOperator)
            {
                // A PowerShell expression such as `($?)` or `$x -eq 1`, not a command.
                Record(Outcome.Benign, command);
                return dir;
            }

            if (programWord.Contains('$', StringComparison.Ordinal) || (mode == LexMode.Cmd && programWord.Contains('%', StringComparison.Ordinal)))
            {
                Unresolvable(local, "variable as command", context);
                Record(Outcome.Other, command);
                return dir;
            }

            Outcome outcome;
            switch (program)
            {
                case "eval" or "iex" or "invoke-expression":
                    Unresolvable(local, "eval", context);
                    outcome = Outcome.Other;
                    break;
                case "cd" or "chdir" or "pushd" or "set-location" or "sl" or "push-location":
                    Record(Outcome.Benign, command);
                    return ChangeDirectory(dir, args, mode);
                case "popd" or "pop-location":
                    Record(Outcome.Benign, command);
                    return dir with { Unknown = programWord };
                case var shell when PosixShells.Contains(shell):
                    {
                        var script = ShellCommandString(args);
                        if (script is null)
                        {
                            outcome = Outcome.Other;
                            break;
                        }

                        RunText(script, LexMode.Posix, local, context, depth + 1);
                        outcome = Outcome.Wrapper;
                        break;
                    }

                case "pwsh" or "powershell":
                    {
                        var script = PowerShellCommandString(args, program == "powershell", ref local);
                        if (script is null)
                        {
                            outcome = Outcome.Other;
                            break;
                        }

                        RunText(script, LexMode.PowerShell, local, context, depth + 1);
                        outcome = Outcome.Wrapper;
                        break;
                    }

                case "cmd":
                    {
                        var script = CmdCommandString(args);
                        if (script is null)
                        {
                            outcome = Outcome.Other;
                            break;
                        }

                        RunText(script, LexMode.Cmd, local, context, depth + 1);
                        outcome = Outcome.Wrapper;
                        break;
                    }

                case "git":
                    outcome = Git(args, local, gitDirOverride, viaXargs, isHub: false, mode, context, depth);
                    break;
                case "hub":
                    outcome = Git(args, local, gitDirOverride, viaXargs, isHub: true, mode, context, depth);
                    break;
                case "gh":
                    outcome = Gh(args, local);
                    break;
                default:
                    outcome = Outcome.Other;
                    break;
            }

            Record(outcome, command);
            return dir;
        }

        /// <summary>
        /// Skips a PowerShell assignment target (<c>$r = git …</c>, <c>$r=git …</c>, <c>$r += …</c>) so the
        /// command on its right is analysed; returns <see langword="false"/> when the word is not one.
        /// </summary>
        private static bool SkipPowerShellAssignment(List<string> words, ref int i)
        {
            var w = words[i];
            var eq = w.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                var rest = w[(eq + 1)..];
                if (rest.Length == 0)
                {
                    i++;
                }
                else
                {
                    words[i] = rest;
                }

                return true;
            }

            if (i + 1 < words.Count && words[i + 1].Length > 0)
            {
                var next = words[i + 1];
                var at = next.IndexOf('=', StringComparison.Ordinal);
                if (at >= 0 && at <= 1 && (at == 0 || next[0] is '+' or '-' or '*' or '/' or '?'))
                {
                    var rest = next[(at + 1)..];
                    if (rest.Length == 0)
                    {
                        i += 2;
                    }
                    else
                    {
                        words[i + 1] = rest;
                        i++;
                    }

                    return true;
                }
            }

            return false;
        }

        private static int SkipEnv(List<string> words, int i, ref Dir local)
        {
            while (i < words.Count)
            {
                var w = words[i];
                if (w == "--")
                {
                    return i + 1;
                }

                if (w is "-u" or "--unset")
                {
                    i += 2;
                }
                else if (w is "-C" or "--chdir")
                {
                    if (i + 1 < words.Count)
                    {
                        local = local.Change(words[i + 1]);
                    }

                    i += 2;
                }
                else if (w.StartsWith("--chdir=", StringComparison.Ordinal))
                {
                    local = local.Change(w["--chdir=".Length..]);
                    i++;
                }
                else if (w is "-S" or "--split-string" || w.StartsWith("--split-string=", StringComparison.Ordinal)
                    || (w.StartsWith("-S", StringComparison.Ordinal) && w.Length > 2))
                {
                    string value;
                    if (w is "-S" or "--split-string")
                    {
                        if (i + 1 >= words.Count)
                        {
                            return i + 1;
                        }

                        value = words[i + 1];
                        words.RemoveAt(i + 1);
                    }
                    else
                    {
                        value = w.StartsWith("-S", StringComparison.Ordinal) ? w[2..] : w["--split-string=".Length..];
                    }

                    words.RemoveAt(i);
                    var split = ShellLexer.Lex(value).Commands.SelectMany(c => c.Words).ToList();
                    words.InsertRange(i, split);
                }
                else if (w.Length > 1 && w[0] == '-')
                {
                    i++;
                }
                else
                {
                    return i;
                }
            }

            return i;
        }

        private static Dir ChangeDirectory(Dir dir, List<string> args, LexMode mode)
        {
            var k = 0;
            while (k < args.Count)
            {
                var a = args[k];
                if (a is "-P" or "-L" or "-e" or "-@" || (mode == LexMode.Cmd && a.Equals("/d", StringComparison.OrdinalIgnoreCase)))
                {
                    k++;
                }
                else if (a == "--")
                {
                    k++;
                    break;
                }
                else if (a.Equals("-Path", StringComparison.OrdinalIgnoreCase) || a.Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase)
                    || a.Equals("-PassThru", StringComparison.OrdinalIgnoreCase))
                {
                    k++;
                }
                else
                {
                    break;
                }
            }

            return k < args.Count ? dir.Change(args[k]) : dir with { Unknown = "~" };
        }

        /// <summary>The argument of <c>-c</c> in <c>bash -c</c>, <c>-lc</c>, <c>-ec</c> …; <see langword="null"/> for a script or stdin.</summary>
        private static string? ShellCommandString(List<string> args)
        {
            var hasC = false;
            for (var k = 0; k < args.Count; k++)
            {
                var a = args[k];
                if (a == "--")
                {
                    return hasC && k + 1 < args.Count ? args[k + 1] : null;
                }

                if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    if (a is "--rcfile" or "--init-file")
                    {
                        k++;
                    }

                    continue;
                }

                if (a.Length > 1 && a[0] is '-' or '+')
                {
                    if (a is "-o" or "+o" or "-O" or "+O")
                    {
                        k++;
                    }
                    else if (a[0] == '-' && a.Contains('c', StringComparison.Ordinal))
                    {
                        hasC = true;
                    }

                    continue;
                }

                return hasC ? a : null;
            }

            return null;
        }

        private static string? PowerShellCommandString(List<string> args, bool windowsPowerShell, ref Dir local)
        {
            for (var k = 0; k < args.Count; k++)
            {
                var a = args[k];
                if (a.Length < 2 || a[0] != '-')
                {
                    // pwsh treats a first positional argument as -File, Windows PowerShell as -Command.
                    return windowsPowerShell ? JoinRest(args, k, LexMode.PowerShell) : null;
                }

                var name = a.TrimStart('-').ToLowerInvariant();
                if (name is "c" or "command" || (name.Length >= 3 && "command".StartsWith(name, StringComparison.Ordinal)))
                {
                    return JoinRest(args, k + 1, LexMode.PowerShell);
                }

                if (name is "commandwithargs" or "cwa")
                {
                    return k + 1 < args.Count ? args[k + 1] : null;
                }

                if (name is "file" or "f" or "encodedcommand" or "e" or "ec" or "enc")
                {
                    return null;
                }

                if (name is "workingdirectory" or "wd")
                {
                    if (k + 1 < args.Count)
                    {
                        local = local.Change(args[k + 1]);
                    }

                    k++;
                }
                else if (name is "executionpolicy" or "ex" or "ep" or "windowstyle" or "w" or "outputformat" or "o"
                    or "of" or "inputformat" or "inp" or "if" or "configurationname" or "config" or "custompipename"
                    or "settingsfile" or "settings" or "version" or "v")
                {
                    k++;
                }
            }

            return null;
        }

        private static string? CmdCommandString(List<string> args)
        {
            for (var k = 0; k < args.Count; k++)
            {
                var a = args[k];
                if (a.Length < 2 || a[0] != '/')
                {
                    return null;
                }

                if (a.Equals("/c", StringComparison.OrdinalIgnoreCase) || a.Equals("/k", StringComparison.OrdinalIgnoreCase))
                {
                    return JoinRest(args, k + 1, LexMode.Cmd);
                }
            }

            return null;
        }

        private Outcome Git(List<string> args, Dir dir, bool gitDirOverride, bool viaXargs, bool isHub, LexMode mode, string context, int depth)
        {
            var inline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var j = 0;
            while (j < args.Count)
            {
                var a = args[j];
                if (a == "-C")
                {
                    if (j + 1 >= args.Count)
                    {
                        return Outcome.Other;
                    }

                    dir = dir.Change(args[j + 1]);
                    j += 2;
                }
                else if (a == "-c")
                {
                    if (j + 1 >= args.Count)
                    {
                        return Outcome.Other;
                    }

                    var kv = args[j + 1];
                    var eq = kv.IndexOf('=', StringComparison.Ordinal);
                    if (eq > 0 && kv.StartsWith("alias.", StringComparison.OrdinalIgnoreCase))
                    {
                        inline[kv["alias.".Length..eq]] = kv[(eq + 1)..];
                    }

                    j += 2;
                }
                else if (a is "--git-dir" or "--work-tree")
                {
                    gitDirOverride = true;
                    j += 2;
                }
                else if (a.StartsWith("--git-dir=", StringComparison.Ordinal) || a.StartsWith("--work-tree=", StringComparison.Ordinal))
                {
                    gitDirOverride = true;
                    j++;
                }
                else if (a is "--namespace" or "--config-env")
                {
                    j += 2;
                }
                else if (GitFlags.Contains(a) || a.StartsWith("--namespace=", StringComparison.Ordinal)
                    || a.StartsWith("--config-env=", StringComparison.Ordinal) || a.StartsWith("--exec-path=", StringComparison.Ordinal))
                {
                    j++;
                }
                else if (a.StartsWith('-'))
                {
                    // --version, --help, --exec-path, --list-cmds=… or an option git rejects: no subcommand runs.
                    return Outcome.Other;
                }
                else
                {
                    break;
                }
            }

            if (j >= args.Count)
            {
                return Outcome.Other;
            }

            var state = new GitCall(dir, inline, gitDirOverride, viaXargs, isHub, mode, null);
            return Dispatch(args[j], args.GetRange(j + 1, args.Count - j - 1), state, context, depth);
        }

        private sealed record GitCall(
            Dir Dir,
            Dictionary<string, string> Inline,
            bool GitDirOverride,
            bool ViaXargs,
            bool IsHub,
            LexMode Mode,
            HashSet<string>? Visited);

        private Outcome Dispatch(string sub, List<string> rest, GitCall call, string context, int depth)
        {
            var dir = call.Dir;
            if (sub.Contains('$', StringComparison.Ordinal) || (call.Mode == LexMode.Cmd && sub.Contains('%', StringComparison.Ordinal)))
            {
                Unresolvable(dir, "variable as command", context);
                return Outcome.Other;
            }

            if (call.IsHub && sub.Equals("pull-request", StringComparison.OrdinalIgnoreCase))
            {
                return PullRequest(dir, HubHead(rest), dryRun: false);
            }

            if (!KnownGitSubcommands.Contains(sub))
            {
                return Alias(sub, rest, call, context, depth);
            }

            switch (sub.ToLowerInvariant())
            {
                case "commit":
                    if (call.GitDirOverride || GitEnvironmentChanged)
                    {
                        Actions.Add(new UnresolvableAction(dir.Known, "GIT_DIR override"));
                    }
                    else if (!dir.IsKnown)
                    {
                        Actions.Add(new DirectoryAction(dir.Known, dir.Unknown!));
                    }
                    else
                    {
                        var (all, dryRun, pathLimited) = ParseCommit(rest);
                        if (call.ViaXargs)
                        {
                            pathLimited ??= "xargs";
                        }

                        Actions.Add(new CommitAction(dir.Known, all, dryRun, pathLimited, _adds.ToArray(), _blocking, _interactiveAdd));
                    }

                    return Outcome.Other;
                case "push":
                    if (call.GitDirOverride || GitEnvironmentChanged)
                    {
                        Actions.Add(new UnresolvableAction(dir.Known, "GIT_DIR override"));
                    }
                    else if (!dir.IsKnown)
                    {
                        Actions.Add(new DirectoryAction(dir.Known, dir.Unknown!));
                    }
                    else
                    {
                        var push = ParsePush(rest, dir.Known);
                        Actions.Add(call.ViaXargs && push.DisallowedToken is null ? push with { DisallowedToken = "xargs" } : push);
                    }

                    return Outcome.Other;
                case "add" or "stage":
                    return call.GitDirOverride || call.ViaXargs || !dir.IsKnown || rest.Any(a => HasVariable(a, call.Mode))
                        ? Outcome.Other // cannot be replayed with the same meaning
                        : ClassifyAdd(rest, dir.Known);
                case "status" or "diff" or "log" or "show":
                    return Outcome.Benign;
                default:
                    return Outcome.Other;
            }
        }

        private Outcome Alias(string sub, List<string> rest, GitCall call, string context, int depth)
        {
            var dir = call.Dir;
            if (!call.Inline.TryGetValue(sub, out var value))
            {
                if (!dir.IsKnown)
                {
                    // Aliases of an unknown repository cannot be read (FR-020 rule for the text).
                    if (MentionsGatedWords(context))
                    {
                        Actions.Add(new DirectoryAction(dir.Known, dir.Unknown!));
                    }

                    return Outcome.Other;
                }

                var aliases = Aliases(dir.Known);
                if (aliases is null || !aliases.TryGetValue(sub, out value))
                {
                    // Not a git command: git fails without running anything.
                    return Outcome.Other;
                }
            }

            var visited = call.Visited ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var aliasContext = context + "\n" + value;
            if (!visited.Add(sub) || visited.Count > MaxAliasExpansions)
            {
                Unresolvable(dir, $"unresolved alias '{sub}'", aliasContext);
                return Outcome.Other;
            }

            if (value.StartsWith('!'))
            {
                if (call.GitDirOverride)
                {
                    Unresolvable(dir, "GIT_DIR override", aliasContext);
                    return Outcome.Other;
                }

                // git appends the call's arguments to the shell command.
                var body = value[1..] + string.Concat(rest.Select(r => " " + PosixQuote(r)));
                RunText(body, LexMode.Posix, dir, aliasContext, depth + 1);
                return Outcome.Wrapper;
            }

            var lex = ShellLexer.Lex(value);
            if (lex.Unresolvable is not null || lex.Commands.Count != 1)
            {
                Unresolvable(dir, $"unresolved alias '{sub}'", aliasContext);
                return Outcome.Other;
            }

            var words = lex.Commands[0].Words;
            var expanded = new List<string>(words.Count - 1 + rest.Count);
            expanded.AddRange(words.Skip(1));
            expanded.AddRange(rest);
            return Dispatch(words[0], expanded, call with { Visited = visited }, aliasContext, depth);
        }

        private Dictionary<string, string>? Aliases(string directory)
        {
            if (aliasResolver is null)
            {
                return null;
            }

            if (!_aliasCache.TryGetValue(directory, out var aliases))
            {
                aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (key, value) in aliasResolver(directory))
                {
                    var name = key.StartsWith("alias.", StringComparison.OrdinalIgnoreCase) ? key["alias.".Length..] : key;
                    aliases[name] = value;
                }

                _aliasCache[directory] = aliases;
            }

            return aliases;
        }

        private static Outcome ClassifyAdd(List<string> rest, string directory)
        {
            for (var k = 0; k < rest.Count; k++)
            {
                var a = rest[k];
                if (a == "--")
                {
                    break;
                }

                if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    var eq = a.IndexOf('=', StringComparison.Ordinal);
                    var name = ResolveLong(eq < 0 ? a[2..] : a[2..eq], AddLong);
                    switch (name)
                    {
                        case "patch" or "interactive" or "edit":
                            return new Outcome(Kind.InteractiveAdd, Token: a);
                        case "dry-run":
                            return new Outcome(Kind.Ignored);
                        case "pathspec-from-file":
                            {
                                var value = eq >= 0 ? a[(eq + 1)..] : (k + 1 < rest.Count ? rest[k + 1] : string.Empty);
                                if (value == "-")
                                {
                                    // Reads stdin: cannot be replayed.
                                    return Outcome.Other;
                                }

                                break;
                            }
                    }
                }
                else if (a.Length > 1 && a[0] == '-')
                {
                    if (a.AsSpan(1).IndexOfAny("pie") >= 0)
                    {
                        return new Outcome(Kind.InteractiveAdd, Token: a);
                    }

                    if (a.Contains('n', StringComparison.Ordinal))
                    {
                        return new Outcome(Kind.Ignored);
                    }
                }
            }

            return new Outcome(Kind.Add, new AddReplay(directory, rest.ToArray()));
        }

        private static (bool All, bool DryRun, string? PathLimited) ParseCommit(List<string> rest)
        {
            var all = false;
            var dryRun = false;
            string? pathLimited = null;
            for (var k = 0; k < rest.Count; k++)
            {
                var a = rest[k];
                if (a == "--")
                {
                    if (k + 1 < rest.Count)
                    {
                        pathLimited ??= rest[k + 1];
                    }

                    break;
                }

                if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    var eq = a.IndexOf('=', StringComparison.Ordinal);
                    var name = ResolveLong(eq < 0 ? a[2..] : a[2..eq], CommitLongNoValue, CommitLongWithValue);
                    if (name is null)
                    {
                        continue; // unknown or ambiguous: git refuses the command
                    }

                    if (eq < 0 && Array.IndexOf(CommitLongWithValue, name) >= 0)
                    {
                        k++;
                    }

                    if (name == "all")
                    {
                        all = true;
                    }
                    else if (name == "dry-run")
                    {
                        dryRun = true;
                    }
                    else if (Array.IndexOf(CommitPathLimiting, name) >= 0)
                    {
                        pathLimited ??= a;
                    }

                    continue;
                }

                if (a.Length > 1 && a[0] == '-')
                {
                    for (var p = 1; p < a.Length; p++)
                    {
                        var c = a[p];
                        if (c == 'a')
                        {
                            all = true;
                        }
                        else if (c is 'o' or 'i' or 'p')
                        {
                            pathLimited ??= a;
                        }
                        else if (c is 'm' or 'F' or 'C' or 'c' or 't')
                        {
                            if (p == a.Length - 1)
                            {
                                k++; // the value is the next word
                            }

                            break; // otherwise the rest of the word is the value
                        }
                        else if (c is 'S' or 'u')
                        {
                            break; // optional value, attached only
                        }
                    }

                    continue;
                }

                // A positional argument is a pathspec.
                pathLimited ??= a;
            }

            return (all, dryRun, pathLimited);
        }

        private static PushAction ParsePush(List<string> rest, string directory)
        {
            var positionals = new List<string>();
            var dryRun = false;
            string? disallowed = null;
            var onlyPositionals = false;
            foreach (var a in rest)
            {
                if (!onlyPositionals && a == "--")
                {
                    onlyPositionals = true;
                    continue;
                }

                if (!onlyPositionals && a.StartsWith("--", StringComparison.Ordinal))
                {
                    var eq = a.IndexOf('=', StringComparison.Ordinal);
                    var name = ResolveLong(eq < 0 ? a[2..] : a[2..eq], PushAllowed, PushOther);
                    var allowed = name is not null && Array.IndexOf(PushAllowed, name) >= 0
                        && (eq < 0 || name == "force-with-lease");
                    if (!allowed)
                    {
                        disallowed ??= a;
                    }
                    else if (name == "dry-run")
                    {
                        dryRun = true;
                    }

                    continue;
                }

                if (!onlyPositionals && a.Length > 1 && a[0] == '-')
                {
                    foreach (var c in a.AsSpan(1))
                    {
                        if (c == 'n')
                        {
                            dryRun = true;
                        }
                        else if (c is not ('u' or 'f' or 'q' or 'v'))
                        {
                            disallowed ??= a;
                            break;
                        }
                    }

                    continue;
                }

                positionals.Add(a);
                if (positionals.Count > 2)
                {
                    disallowed ??= a;
                }
            }

            return new PushAction(
                directory,
                positionals.Count > 0 ? positionals[0] : null,
                positionals.Count > 1 ? positionals[1] : null,
                dryRun,
                disallowed);
        }

        private Outcome Gh(List<string> args, Dir dir)
        {
            var j = 0;
            while (j < args.Count && args[j].StartsWith('-'))
            {
                if (args[j] is "-R" or "--repo")
                {
                    j += 2;
                }
                else if (args[j].StartsWith("--repo=", StringComparison.Ordinal))
                {
                    j++;
                }
                else
                {
                    return Outcome.Other;
                }
            }

            if (j + 1 >= args.Count || !args[j].Equals("pr", StringComparison.OrdinalIgnoreCase)
                || !(args[j + 1].Equals("create", StringComparison.OrdinalIgnoreCase) || args[j + 1].Equals("new", StringComparison.OrdinalIgnoreCase)))
            {
                return Outcome.Other;
            }

            string? head = null;
            var dryRun = false;
            for (var k = j + 2; k < args.Count; k++)
            {
                var a = args[k];
                if (a is "-H" or "--head")
                {
                    head = k + 1 < args.Count ? args[k + 1] : head;
                    k++;
                }
                else if (a.StartsWith("--head=", StringComparison.Ordinal))
                {
                    head = a["--head=".Length..];
                }
                else if (a.StartsWith("-H", StringComparison.Ordinal))
                {
                    head = a[2..];
                }
                else if (a == "--dry-run")
                {
                    dryRun = true;
                }
                else if (GhPrValueFlags.Contains(a))
                {
                    k++;
                }
            }

            return PullRequest(dir, head, dryRun);
        }

        private static string? HubHead(List<string> rest)
        {
            string? head = null;
            for (var k = 0; k < rest.Count; k++)
            {
                var a = rest[k];
                if (a is "-h" or "--head")
                {
                    head = k + 1 < rest.Count ? rest[k + 1] : head;
                    k++;
                }
                else if (a.StartsWith("--head=", StringComparison.Ordinal))
                {
                    head = a["--head=".Length..];
                }
                else if (HubPrValueFlags.Contains(a))
                {
                    k++;
                }
            }

            return head;
        }

        private Outcome PullRequest(Dir dir, string? head, bool dryRun)
        {
            Actions.Add(dir.IsKnown
                ? new PullRequestAction(dir.Known, head, dryRun)
                : new DirectoryAction(dir.Known, dir.Unknown!));
            return Outcome.Other;
        }
    }
}
