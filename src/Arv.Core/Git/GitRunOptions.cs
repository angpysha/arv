namespace Arv.Core;

/// <summary>Per-invocation options for <see cref="Git.Run(string, GitRunOptions, string[])"/> and <see cref="Git.RunRaw"/>.</summary>
public sealed record GitRunOptions
{
    /// <summary>
    /// Environment variables for this call only. They are applied after the ones given to the
    /// <see cref="Git"/> constructor and override them; a <see langword="null"/> value removes the variable.
    /// </summary>
    public IReadOnlyDictionary<string, string?>? Environment { get; init; }

    /// <summary>Bytes written to git's stdin (asynchronously, while stdout and stderr are read); then stdin is closed.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Raw process input; contract core-api §1.")]
    public byte[]? StandardInput { get; init; }
}
