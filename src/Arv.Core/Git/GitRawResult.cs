namespace Arv.Core;

/// <summary>
/// Outcome of one <c>git</c> invocation with stdout kept as raw bytes (no decoding, no <c>\r\n</c>
/// normalization). <paramref name="Stderr"/> is decoded as UTF-8 with <c>\r\n</c> normalized to <c>\n</c>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Raw process output; contract core-api §1.")]
public sealed record GitRawResult(int ExitCode, byte[] Stdout, string Stderr)
{
    public bool Success => ExitCode == 0;
}
