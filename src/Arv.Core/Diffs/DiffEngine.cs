using Arv.Core.Snapshots;

namespace Arv.Core.Diffs;

/// <summary>
/// Structured diff between two trees (FR-019…FR-025, R-DIFF-1). Runs two <c>diff-tree</c> commands
/// with the same options: <c>--raw --numstat -z</c> gives statuses, unquoted paths and counters,
/// <c>-p</c> gives the hunks; patch sections are matched to raw records by order. Both commands are
/// plumbing, so user settings (<c>diff.noprefix</c>, <c>color.ui</c>, <c>diff.external</c>,
/// <c>core.autocrlf</c>, …) do not affect the result; <c>-l0</c> overrides <c>diff.renameLimit</c>.
/// Entries under <c>.arv/</c> never appear (FR-003).
/// </summary>
public static class DiffEngine
{
    private const string ArvDirectory = ".arv";

    /// <summary>
    /// Diff from <paramref name="fromTreeish"/> to <paramref name="toTreeish"/> (tree hashes or
    /// expressions such as <c>&lt;sha&gt;^{tree}</c>, passed to git as given).
    /// </summary>
    /// <exception cref="ArvException">A treeish cannot be resolved, or git output is inconsistent.</exception>
    public static TreeDiff Compute(RepoInfo repo, Git git, string fromTreeish, string toTreeish)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(fromTreeish);
        ArgumentException.ThrowIfNullOrEmpty(toTreeish);

        var raw = git.RunRaw(
            repo.Root, null,
            "-c", "core.quotepath=off", "diff-tree", "-r", "-z", "-M", "-l0", "--raw", "--numstat",
            fromTreeish, toTreeish);
        if (!raw.Success)
        {
            throw TempIndex.Failure("cannot compute the diff", raw.Stderr);
        }

        var patch = git.RunRaw(
            repo.Root, null,
            "-c", "core.quotepath=off", "diff-tree", "-r", "-M", "-l0", "-p",
            "--no-color", "--no-ext-diff", "--no-textconv", "--unified=3",
            fromTreeish, toTreeish);
        if (!patch.Success)
        {
            throw TempIndex.Failure("cannot compute the diff", patch.Stderr);
        }

        var entries = RawDiffParser.Parse(raw.Stdout);
        var sections = PatchParser.Parse(patch.Stdout);

        // Match first, filter afterwards: dropping .arv/ entries before matching would shift the pairing.
        var files = new List<FileDiff>(entries.Count);
        var next = 0;
        foreach (var entry in entries)
        {
            var matched = TakeSections(entry, sections, ref next);
            if (!IsArvPath(entry.Path) && !(entry.OldPath is { } old && IsArvPath(old)))
            {
                files.Add(Build(entry, matched));
            }
        }

        if (next != sections.Count)
        {
            throw Mismatch();
        }

        return new TreeDiff { Files = files };
    }

    /// <summary>
    /// One section per entry; a typechange (<c>T</c>) has two: the old side as a deleted file,
    /// then the new side as a new file.
    /// </summary>
    private static List<PatchSection> TakeSections(RawDiffEntry entry, IReadOnlyList<PatchSection> sections, ref int next)
    {
        if (next >= sections.Count)
        {
            throw Mismatch();
        }

        var first = sections[next++];
        var result = new List<PatchSection>(2) { first };

        if (entry.IsTypeChange && first.IsDeletedFile && next < sections.Count && sections[next].IsNewFile)
        {
            result.Add(sections[next++]);
        }

        return result;
    }

    private static FileDiff Build(RawDiffEntry entry, List<PatchSection> sections)
    {
        var isBinary = entry.IsBinary || sections.Exists(s => s.IsBinary);
        var isTooLarge = entry.Added + entry.Deleted > DiffLimits.MaxChangedLines || sections.Exists(s => s.IsTooLarge);

        IReadOnlyList<DiffHunk> hunks;
        if (isBinary || isTooLarge)
        {
            hunks = [];
        }
        else if (sections.Count == 1)
        {
            hunks = sections[0].Hunks;
        }
        else
        {
            hunks = sections.SelectMany(s => s.Hunks).ToList();
        }

        return new FileDiff
        {
            Path = entry.Path,
            OldPath = entry.Status == FileChangeStatus.Renamed ? entry.OldPath : null,
            Status = entry.Status,
            OldMode = entry.OldMode,
            NewMode = entry.NewMode,
            IsBinary = isBinary,
            IsTooLarge = isTooLarge,
            Added = isBinary ? 0 : entry.Added,
            Deleted = isBinary ? 0 : entry.Deleted,
            Hunks = hunks,
        };
    }

    private static bool IsArvPath(string path) =>
        path == ArvDirectory || path.StartsWith(ArvDirectory + "/", StringComparison.Ordinal);

    private static ArvException Mismatch() =>
        new("unexpected git diff-tree output: patch sections do not match the file list.");
}
