namespace Arv.Core;

/// <summary>Outcome of one <c>git</c> invocation. Line endings in both streams are normalized to <c>\n</c>.</summary>
public sealed record GitResult(int ExitCode, string Stdout, string Stderr)
{
    public bool Success => ExitCode == 0;
}
