namespace Arv.Core.Gate;

/// <summary>
/// An action in an agent's shell command that the gate must decide on (specs/006-gate-and-init/data-model.md).
/// <see cref="Directory"/> is the absolute native directory the action runs in (the hook's cwd after
/// literal <c>cd</c> and <c>git -C</c>), or the last known one for <see cref="DirectoryAction"/>.
/// </summary>
public abstract record GatedAction(string Directory);

/// <summary>A <c>git add</c> that runs before a commit in the same command; replayed on a copy of the index (FR-013).</summary>
public sealed record AddReplay(string Directory, IReadOnlyList<string> Args);

/// <summary><c>git commit</c> (FR-011…FR-014).</summary>
/// <param name="All"><c>-a</c>/<c>--all</c>.</param>
/// <param name="DryRun"><c>--dry-run</c>.</param>
/// <param name="PathLimitedToken">The token that makes the commit path-limited or interactive (paths, <c>-o</c>, <c>-i</c>, <c>-p</c>, <c>--interactive</c>, <c>--pathspec-from-file</c>); <c>null</c> otherwise.</param>
/// <param name="PrecedingAdds"><c>git add</c> segments before the commit, in order.</param>
/// <param name="BlockingSegment">Raw text of the first other segment before the commit that may change files; <c>null</c> if none.</param>
/// <param name="InteractiveAdd">A preceding <c>git add -p/-i/-e</c> token; <c>null</c> if none.</param>
public sealed record CommitAction(
    string Directory,
    bool All,
    bool DryRun,
    string? PathLimitedToken,
    IReadOnlyList<AddReplay> PrecedingAdds,
    string? BlockingSegment,
    string? InteractiveAdd) : GatedAction(Directory);

/// <summary><c>git push</c> (FR-015).</summary>
/// <param name="Remote">First positional argument; <c>null</c> for the upstream.</param>
/// <param name="Refspec">Second positional argument (at most one is allowed); <c>null</c> if absent.</param>
/// <param name="DisallowedToken">The first flag or argument outside the allowed simple forms; <c>null</c> if none.</param>
public sealed record PushAction(
    string Directory,
    string? Remote,
    string? Refspec,
    bool DryRun,
    string? DisallowedToken) : GatedAction(Directory);

/// <summary><c>gh pr create</c> or <c>hub pull-request</c> (FR-017).</summary>
/// <param name="Head">Value of <c>--head</c>/<c>-H</c>; <c>null</c> if absent.</param>
public sealed record PullRequestAction(string Directory, string? Head, bool DryRun) : GatedAction(Directory);

/// <summary>A shell command that touches arv's protected hook configuration (FR-025).</summary>
/// <param name="Target">The protected file or word found, e.g. <c>.claude/settings.json</c> or <c>disableAllHooks</c>.</param>
public sealed record TamperAction(string Directory, string Target) : GatedAction(Directory);

/// <summary>A command the lexer cannot analyse safely that mentions git/gh/hub with commit/push/pr (FR-020).</summary>
/// <param name="Reason">E.g. <c>command substitution</c>, <c>eval</c>, <c>unresolved alias 'x'</c>.</param>
public sealed record UnresolvableAction(string Directory, string Reason) : GatedAction(Directory);

/// <summary>A gated action follows a <c>cd</c>/<c>-C</c> whose target cannot be resolved literally (FR-021).</summary>
/// <param name="Path">The unresolvable path text as written.</param>
public sealed record DirectoryAction(string Directory, string Path) : GatedAction(Directory);
