namespace Arv.Cli.Output;

/// <summary>Exit codes of agent commands (docs/plan.md §4.3, specs/005-agent-cli/contracts/cli.md).</summary>
public static class ExitCodes
{
    /// <summary>Success; for <c>show</c> also <c>approved</c>/<c>pending</c>, for <c>wait</c> <c>approved</c>.</summary>
    public const int Ok = 0;

    /// <summary>Runtime error (stderr carries <c>arv: &lt;message&gt;</c>).</summary>
    public const int Error = 1;

    /// <summary>The latest round's verdict is <c>changes_requested</c>.</summary>
    public const int ChangesRequested = 2;

    /// <summary><c>wait</c> timed out without a verdict.</summary>
    public const int Timeout = 3;
}
