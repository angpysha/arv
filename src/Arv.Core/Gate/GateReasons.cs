using Arv.Core.Reviews;

namespace Arv.Core.Gate;

/// <summary>
/// The <c>reason</c>/<c>next</c> texts of <c>arv gate</c> (specs/006-gate-and-init/contracts/cli.md,
/// "Причини"). They are part of the agent-facing contract: change them only together with the contract.
/// </summary>
public static class GateReasons
{
    public const string NextApproved = "Approved. Commit without changing files.";
    public const string NextSubmit = "Run arv submit -m <summary>, then wait for the verdict.";
    public const string NextFixThreads = "Fix the open threads, then run arv submit -m <summary>.";
    public const string NextNewReview = "Run arv submit -m <summary> to start a new review.";
    public const string NextStageAll = "Stage only approved files (git add -A for all of them, or git add <files> for part), then commit.";
    public const string NextCommitAll = "Stage the approved files first (git add -A, or git add <files>), then run git commit -m <message>.";
    public const string NextSeparateCommit = "Run git commit as a separate command.";
    public const string NextAddAll = "Use git add -A, then commit.";
    public const string NextPushCurrent = "Push only the current branch: git push [<remote>] [<branch>].";
    public const string NextCommitApproved = "Commit only approved changes, or submit a new round.";
    public const string NextPushFirst = "Push the approved commit first, then create the pull request.";
    public const string NextPrCurrent = "Create the pull request from the current branch.";
    public const string NextPlain = "Run git commit, git push or gh pr create as a plain command.";
    public const string NextRepoDir = "Run the command from the repository directory.";
    public const string NextSwitchBranch = "Switch to the reviewed branch.";
    public const string NextInitialCommit = "Create an initial commit first.";
    public const string NextAskHuman = "Ask the human to change hook settings.";
    public const string NextFix = "Fix the problem or ask the human.";

    public static GateDecision NoReview(string branch) =>
        GateDecision.Closed($"no review for branch '{branch}'.", NextSubmit);

    public static GateDecision Pending(ReviewId review, int round) =>
        GateDecision.Closed(
            $"review {review.Format()} round {round} is waiting for a verdict.",
            $"Wait for the human verdict (arv show {review.Format()}), then retry.",
            review.Format(),
            round);

    public static GateDecision ChangesRequested(ReviewId review, int round) =>
        GateDecision.Closed($"review {review.Format()} round {round} has changes requested.", NextFixThreads, review.Format(), round);

    public static GateDecision ReviewClosed(ReviewId review, int round) =>
        GateDecision.Closed($"review {review.Format()} is closed.", NextNewReview, review.Format(), round);

    public static GateDecision FilesChanged(ReviewId review, int round) =>
        GateDecision.Closed($"files changed since review {review.Format()} round {round} was approved.", NextSubmit, review.Format(), round);

    public static GateDecision CommitMismatch(ReviewId review, int round) =>
        GateDecision.Closed(
            $"the commit would contain changes that are not in the approved state of review {review.Format()} round {round}.",
            NextStageAll,
            review.Format(),
            round);

    public static GateDecision PathLimited() =>
        GateDecision.Closed("path-limited or interactive commits bypass the review.", NextCommitAll);

    public static GateDecision SegmentBeforeCommit(string segment) =>
        GateDecision.Closed($"'{segment}' runs before git commit and may change files.", NextSeparateCommit);

    public static GateDecision InteractiveAdd() =>
        GateDecision.Closed("interactive git add cannot be checked.", NextAddAll);

    public static GateDecision PushForm(string token) =>
        GateDecision.Closed($"this git push form is not allowed: {token}.", NextPushCurrent);

    public static GateDecision HeadMismatch(ReviewId review, int round) =>
        GateDecision.Closed(
            $"HEAD contains changes that are not in the approved state of review {review.Format()} round {round}.",
            NextCommitApproved,
            review.Format(),
            round);

    public static GateDecision NotPushed() =>
        GateDecision.Closed("HEAD is not pushed to its upstream; the pull request would show other changes.", NextPushFirst);

    public static GateDecision ForeignHead(string head) =>
        GateDecision.Closed($"pull requests from another branch ('{head}') are not allowed.", NextPrCurrent);

    public static GateDecision Unresolvable(string why) =>
        GateDecision.Closed($"cannot analyse this command safely ({why}).", NextPlain);

    public static GateDecision UnresolvedDirectory(string path) =>
        GateDecision.Closed($"cannot resolve the directory '{path}'.", NextRepoDir);

    public static GateDecision Detached() => GateDecision.Closed("HEAD is detached.", NextSwitchBranch);

    public static GateDecision NoCommits() => GateDecision.Closed("repository has no commits.", NextInitialCommit);

    public static GateDecision Protected(string target) =>
        GateDecision.Closed($"arv protects agent hook configuration ('{target}').", NextAskHuman);

    public static GateDecision Failed(string message) =>
        GateDecision.Closed($"the arv gate failed: {message.TrimEnd('.')}.", NextFix);
}
