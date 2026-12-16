using Arv.Core.Repo;
using Arv.Core.Reviews;
using Arv.Core.Snapshots;

namespace Arv.Core.Gate;

/// <summary>
/// Decides whether the gate is open for the work tree or for one gated action
/// (specs/006-gate-and-init, FR-001…FR-004, FR-011…FR-017, FR-023). Never writes the real index,
/// the work tree, branches or commits, and never creates <c>.arv/</c>. Every <see cref="ArvException"/>
/// from git or the database becomes a closed <see cref="GateReasons.Failed"/> decision (FR-003).
/// </summary>
public static class GateEvaluator
{
    private const string HeadRef = "HEAD";
    private const string HeadsPrefix = "refs/heads/";

    /// <summary>
    /// <c>arv gate</c> without <c>--hook</c> (FR-004): the work tree snapshot
    /// (<see cref="Snapshotter.ComputeTree"/>) against the approved tree of the current branch.
    /// </summary>
    public static GateDecision EvaluateWorkTree(RepoInfo repo, Git git)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        try
        {
            if (!TryGetBranch(repo, git, out var branch, out var closed))
            {
                return closed;
            }

            var state = ApprovalLookup.Find(repo, git, branch);
            if (CheckApproval(state, branch) is { } notApproved)
            {
                return notApproved;
            }

            var approved = state!;
            if (!string.Equals(Snapshotter.ComputeTree(repo, git), approved.Tree, StringComparison.Ordinal))
            {
                return GateReasons.FilesChanged(approved.Review, approved.Round);
            }

            return GateDecision.Open(approved.Review.Format(), approved.Round);
        }
        catch (ArvException e)
        {
            return GateReasons.Failed(e.Message);
        }
    }

    /// <summary>
    /// Decision for <paramref name="action"/>. For commit, push and pull-request actions
    /// <paramref name="repo"/> must be the repository containing <see cref="GatedAction.Directory"/>;
    /// tamper, unresolvable and directory actions are closed without looking at the repository.
    /// </summary>
    public static GateDecision Evaluate(RepoInfo repo, Git git, GatedAction action)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            return action switch
            {
                CommitAction commit => EvaluateCommit(repo, git, commit),
                PushAction push => EvaluatePush(repo, git, push),
                PullRequestAction pr => EvaluatePullRequest(repo, git, pr),
                TamperAction tamper => GateReasons.Protected(tamper.Target),
                UnresolvableAction unresolvable => GateReasons.Unresolvable(unresolvable.Reason),
                DirectoryAction directory => GateReasons.UnresolvedDirectory(directory.Path),
                _ => GateReasons.Failed("unknown gated action " + action.GetType().Name),
            };
        }
        catch (ArvException e)
        {
            return GateReasons.Failed(e.Message);
        }
    }

    /// <summary>
    /// The closed decision for a review state that is not approved (FR-001), or <c>null</c> when the
    /// latest round is approved and the review status is <c>approved</c>. An approved verdict on a
    /// review whose status is not <c>approved</c> (inconsistent data) is treated as pending (fail-closed).
    /// </summary>
    public static GateDecision? CheckApproval(ApprovedState? state, string branch)
    {
        ArgumentNullException.ThrowIfNull(branch);

        if (state is null)
        {
            return GateReasons.NoReview(branch);
        }

        if (state.Status == ReviewStatus.Closed)
        {
            return GateReasons.ReviewClosed(state.Review, state.Round);
        }

        return state.Verdict switch
        {
            Verdict.ChangesRequested => GateReasons.ChangesRequested(state.Review, state.Round),
            Verdict.Approved when state.Status == ReviewStatus.Approved => null,
            _ => GateReasons.Pending(state.Review, state.Round),
        };
    }

    /// <summary>
    /// The current branch; <c>false</c> with <see cref="GateReasons.NoCommits"/> or
    /// <see cref="GateReasons.Detached"/> when there is none. Other git failures propagate.
    /// </summary>
    internal static bool TryGetBranch(RepoInfo repo, Git git, out string branch, out GateDecision closed)
    {
        try
        {
            branch = RepoState.GetHead(repo, git).Branch;
            closed = GateDecision.Pass;
            return true;
        }
        catch (ArvException e) when (string.Equals(e.Message, RepoState.NoCommits, StringComparison.Ordinal))
        {
            branch = string.Empty;
            closed = GateReasons.NoCommits();
            return false;
        }
        catch (ArvException e) when (string.Equals(e.Message, RepoState.DetachedHead, StringComparison.Ordinal))
        {
            branch = string.Empty;
            closed = GateReasons.Detached();
            return false;
        }
    }

    // ---- commit (FR-011…FR-014) ------------------------------------------------------------

    private static GateDecision EvaluateCommit(RepoInfo repo, Git git, CommitAction commit)
    {
        if (commit.DryRun)
        {
            return GateDecision.Pass;
        }

        // Forms close regardless of the review state (FR-014) and need neither git nor the database.
        if (commit.PathLimitedToken is not null)
        {
            return GateReasons.PathLimited();
        }

        if (commit.InteractiveAdd is not null)
        {
            return GateReasons.InteractiveAdd();
        }

        if (commit.BlockingSegment is not null)
        {
            return GateReasons.SegmentBeforeCommit(commit.BlockingSegment);
        }

        if (!TryGetBranch(repo, git, out var branch, out var closed))
        {
            return closed;
        }

        var state = ApprovalLookup.Find(repo, git, branch);
        if (CheckApproval(state, branch) is { } notApproved)
        {
            return notApproved;
        }

        // Both must hold (FR-011). The work-tree check goes first: when files changed after approval,
        // "submit again" is the actionable reason, not "unstage the unapproved files".
        var approved = state!;
        if (!string.Equals(Snapshotter.ComputeTree(repo, git), approved.Tree, StringComparison.Ordinal))
        {
            return GateReasons.FilesChanged(approved.Review, approved.Round);
        }

        // Partial approval: the commit may carry a subset of the approved files, never anything else.
        var predicted = TreeNormalizer.PredictCommitTree(repo, git, commit.PrecedingAdds, commit.All);
        var head = TreeNormalizer.WithoutArv(repo, git, HeadRef);
        if (!TreeNormalizer.HasOnlyApprovedChanges(repo, git, predicted, head, approved.Tree))
        {
            return GateReasons.CommitMismatch(approved.Review, approved.Round);
        }

        return GateDecision.Open(approved.Review.Format(), approved.Round);
    }

    // ---- push (FR-015, FR-016) -------------------------------------------------------------

    private static GateDecision EvaluatePush(RepoInfo repo, Git git, PushAction push)
    {
        if (push.DryRun)
        {
            return GateDecision.Pass;
        }

        if (push.DisallowedToken is not null)
        {
            return GateReasons.PushForm(push.DisallowedToken);
        }

        if (!TryGetBranch(repo, git, out var branch, out var closed))
        {
            return closed;
        }

        if (push.Refspec is not null && !IsAllowedRefspec(push.Refspec, branch))
        {
            return GateReasons.PushForm(push.Refspec);
        }

        return CheckHead(repo, git, branch, out _);
    }

    /// <summary>
    /// <c>HEAD</c>, <c>&lt;current&gt;</c>, <c>refs/heads/&lt;current&gt;</c>, <c>HEAD:&lt;dst&gt;</c> or
    /// <c>&lt;current&gt;:&lt;dst&gt;</c>, optionally with a leading <c>+</c> (force).
    /// </summary>
    private static bool IsAllowedRefspec(string refspec, string branch)
    {
        var spec = refspec.StartsWith('+') ? refspec[1..] : refspec;
        var colon = spec.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return string.Equals(spec, HeadRef, StringComparison.Ordinal)
                || string.Equals(spec, branch, StringComparison.Ordinal)
                || string.Equals(spec, HeadsPrefix + branch, StringComparison.Ordinal);
        }

        var source = spec[..colon];
        var destination = spec[(colon + 1)..];
        if (destination.Length == 0 || destination.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        return string.Equals(source, HeadRef, StringComparison.Ordinal)
            || string.Equals(source, branch, StringComparison.Ordinal);
    }

    // ---- pull request (FR-017) -------------------------------------------------------------

    private static GateDecision EvaluatePullRequest(RepoInfo repo, Git git, PullRequestAction pr)
    {
        if (pr.DryRun)
        {
            return GateDecision.Pass;
        }

        if (!TryGetBranch(repo, git, out var branch, out var closed))
        {
            return closed;
        }

        if (pr.Head is not null && !IsCurrentHead(pr.Head, branch))
        {
            return GateReasons.ForeignHead(pr.Head);
        }

        var head = CheckHead(repo, git, branch, out var approved);
        if (!head.IsOpen)
        {
            return head;
        }

        // Local check only (no network): HEAD must be exactly the upstream of the current branch.
        var upstream = git.Run(repo.Root, "rev-parse", "-q", "--verify", "@{u}^{commit}");
        if (!upstream.Success)
        {
            return GateReasons.NotPushed();
        }

        var local = git.Run(repo.Root, "rev-parse", "-q", "--verify", "HEAD^{commit}");
        if (!local.Success)
        {
            throw new ArvException("cannot resolve HEAD: " + local.Stderr.Trim());
        }

        if (!string.Equals(local.Stdout.Trim(), upstream.Stdout.Trim(), StringComparison.Ordinal))
        {
            return GateReasons.NotPushed();
        }

        return GateDecision.Open(approved!.Review.Format(), approved.Round);
    }

    /// <summary><c>--head</c> equal to the current branch, or <c>&lt;owner&gt;:&lt;current&gt;</c>.</summary>
    private static bool IsCurrentHead(string head, string branch)
    {
        if (string.Equals(head, branch, StringComparison.Ordinal))
        {
            return true;
        }

        var colon = head.IndexOf(':', StringComparison.Ordinal);
        return colon > 0
            && head.IndexOf(':', colon + 1) < 0
            && string.Equals(head[(colon + 1)..], branch, StringComparison.Ordinal);
    }

    // ---- shared ----------------------------------------------------------------------------

    /// <summary>Approval of <paramref name="branch"/>, then <c>HEAD^{tree}</c> without <c>.arv/</c> against it.</summary>
    private static GateDecision CheckHead(RepoInfo repo, Git git, string branch, out ApprovedState? approved)
    {
        approved = ApprovalLookup.Find(repo, git, branch);
        if (CheckApproval(approved, branch) is { } notApproved)
        {
            return notApproved;
        }

        return CheckTree(repo, git, HeadRef, approved!);
    }

    /// <summary>
    /// <paramref name="treeish"/> (without <c>.arv/</c>) against an approved state for push and pull
    /// requests: everything it changes against the round's base must be approved, so a branch that holds
    /// only part of the approved files passes (partial approval, owner decision 2026-12-14).
    /// </summary>
    internal static GateDecision CheckTree(RepoInfo repo, Git git, string treeish, ApprovedState approved)
    {
        var tree = TreeNormalizer.WithoutArv(repo, git, treeish);
        if (!string.Equals(tree, approved.Tree, StringComparison.Ordinal))
        {
            var from = TreeNormalizer.WithoutArv(repo, git, approved.BaseSha);
            if (!TreeNormalizer.HasOnlyApprovedChanges(repo, git, tree, from, approved.Tree))
            {
                return GateReasons.HeadMismatch(approved.Review, approved.Round);
            }
        }

        return GateDecision.Open(approved.Review.Format(), approved.Round);
    }
}
