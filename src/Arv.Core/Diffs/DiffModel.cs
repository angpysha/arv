namespace Arv.Core.Diffs;

// Structured diff (data-model "Модель diff", FR-019…FR-025). Records with init-only properties,
// enums and lists only, so 003 can serialize them with source-generated JSON.

public enum FileChangeStatus { Added, Modified, Deleted, Renamed }

public enum DiffLineKind { Context, Added, Deleted }

/// <summary>Diff between two trees; files are in git order (by path).</summary>
public sealed record TreeDiff
{
    public required IReadOnlyList<FileDiff> Files { get; init; }
}

public sealed record FileDiff
{
    /// <summary>New-side path with '/' separators; the old path for a deleted file.</summary>
    public required string Path { get; init; }

    /// <summary>Old path; set only for <see cref="FileChangeStatus.Renamed"/>.</summary>
    public string? OldPath { get; init; }

    public required FileChangeStatus Status { get; init; }

    /// <summary>Git mode ('100644', '100755', '120000', '160000'); null when the side does not exist.</summary>
    public string? OldMode { get; init; }

    public string? NewMode { get; init; }

    public bool IsBinary { get; init; }

    /// <summary>added + deleted &gt; <see cref="DiffLimits.MaxChangedLines"/> or patch section &gt; <see cref="DiffLimits.MaxPatchBytes"/>.</summary>
    public bool IsTooLarge { get; init; }

    /// <summary>Added lines per numstat; 0 for binary files.</summary>
    public int Added { get; init; }

    public int Deleted { get; init; }

    /// <summary>Empty for binary, too large, empty files, mode-only changes and R100.</summary>
    public required IReadOnlyList<DiffHunk> Hunks { get; init; }
}

public sealed record DiffHunk
{
    public required int OldStart { get; init; }

    public required int OldCount { get; init; }

    public required int NewStart { get; init; }

    public required int NewCount { get; init; }

    /// <summary>Text after the second '@@' without the separating space; may be empty.</summary>
    public required string Header { get; init; }

    public required IReadOnlyList<DiffLine> Lines { get; init; }
}

public sealed record DiffLine
{
    public required DiffLineKind Kind { get; init; }

    /// <summary>Old-side line number for context and deleted lines.</summary>
    public int? OldLine { get; init; }

    /// <summary>New-side line number for context and added lines.</summary>
    public int? NewLine { get; init; }

    /// <summary>Line text without '\n'; the '\r' of a CRLF line is kept.</summary>
    public required string Text { get; init; }

    /// <summary>The line is followed by '\ No newline at end of file'.</summary>
    public bool NoNewlineAtEnd { get; init; }
}
