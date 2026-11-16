namespace Arv.Core.Diffs;

/// <summary>Limits above which a file is marked too large and shown without lines (OQ-1, R-DIFF-1).</summary>
public static class DiffLimits
{
    /// <summary>Maximum added + deleted lines (numstat) of a file with hunks.</summary>
    public const int MaxChangedLines = 10_000;

    /// <summary>Maximum byte length of a file's patch section.</summary>
    public const int MaxPatchBytes = 1 << 20;
}
