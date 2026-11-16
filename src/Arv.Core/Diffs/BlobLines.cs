namespace Arv.Core.Diffs;

/// <summary>Line count of a file in a tree, used to validate thread anchors (R-LINES-1, FR-026).</summary>
public static class BlobLines
{
    /// <summary>
    /// Number of lines of <paramref name="path"/> in <paramref name="treeish"/>: the count of
    /// <c>\n</c> bytes, plus one when the blob is non-empty and does not end with <c>\n</c>
    /// (so an empty file has 0 lines and <c>\r\n</c> counts once). Returns <see langword="null"/>
    /// when the path is not a blob there (missing, a directory or a submodule).
    /// </summary>
    /// <param name="path">Repository path with <c>/</c> separators, relative to the root.</param>
    public static int? Count(RepoInfo repo, Git git, string treeish, string path)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(git);

        var result = git.RunRaw(repo.Root, null, "cat-file", "blob", treeish + ":" + path);
        if (!result.Success)
        {
            return null;
        }

        var content = result.Stdout.AsSpan();
        var lines = content.Count((byte)'\n');
        if (content.Length > 0 && content[^1] != (byte)'\n')
        {
            lines++;
        }

        return lines;
    }
}
