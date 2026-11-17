using Arv.Core;

namespace Arv.Cli.Init;

/// <summary>
/// Maintains a block between two marker lines in a text file (<c>AGENTS.md</c>, <c>.gitignore</c>;
/// FR-029, FR-030, R-INIT-1). Without the file, it is created with the block alone; without the
/// markers, the block is appended after one blank line; with them, only the lines from the begin
/// marker to the end marker (inclusive) are replaced. The file's newline style and BOM are kept.
/// </summary>
public static class MarkedBlock
{
    /// <param name="body">Text between the marker lines, <c>\n</c> line ends, ending with a newline.</param>
    public static InstallResult Install(string workTreeRoot, string relativePath, string beginMarker, string endMarker, string body)
    {
        ArgumentNullException.ThrowIfNull(workTreeRoot);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(beginMarker);
        ArgumentNullException.ThrowIfNull(endMarker);
        ArgumentNullException.ThrowIfNull(body);

        var fullPath = InstallFiles.FullPath(workTreeRoot, relativePath);
        var display = InstallFiles.DisplayPath(workTreeRoot, fullPath);
        var existing = InstallFiles.Read(fullPath, display);

        var lfBody = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (lfBody.Length > 0 && !lfBody.EndsWith('\n'))
        {
            lfBody += "\n";
        }

        var newline = existing?.Newline ?? "\n";
        var block = InstallFiles.WithNewline(beginMarker + "\n" + lfBody + endMarker + "\n", newline);

        string text;
        if (existing is null || existing.Text.Length == 0)
        {
            text = block;
        }
        else
        {
            text = Merge(existing.Text, block, newline, beginMarker, endMarker, display);
        }

        return InstallFiles.WriteIfChanged(fullPath, display, existing, InstallFiles.Encode(text, existing?.HasBom ?? false));
    }

    private static string Merge(string text, string block, string newline, string beginMarker, string endMarker, string display)
    {
        var begin = FindMarkerLine(text, beginMarker, 0);
        if (begin is null)
        {
            var prefix = text;
            if (!prefix.EndsWith('\n'))
            {
                prefix += newline;
            }

            if (!IsBlankLineEnding(prefix))
            {
                prefix += newline;
            }

            return prefix + block;
        }

        var end = FindMarkerLine(text, endMarker, begin.Value.LineEnd);
        if (end is null)
        {
            throw new ArvException(
                $"cannot update '{display}': '{beginMarker}' has no matching '{endMarker}'; fix it and run arv init again.");
        }

        var tail = text[end.Value.LineEnd..];
        var replacement = block;
        if (end.Value.LineEnd == text.Length && !EndsWithNewline(text))
        {
            // The end marker was the last line without a newline; keep the file as it was there.
            replacement = block[..^newline.Length];
        }

        return text[..begin.Value.LineStart] + replacement + tail;
    }

    private static bool EndsWithNewline(string text) => text.EndsWith('\n');

    /// <summary>True when the text ends with an empty line (two consecutive line ends).</summary>
    private static bool IsBlankLineEnding(string text) =>
        text.EndsWith("\n\n", StringComparison.Ordinal) || text.EndsWith("\n\r\n", StringComparison.Ordinal);

    /// <summary>Start of the line equal to <paramref name="marker"/> (ignoring trailing whitespace) and the index after its line end.</summary>
    private static (int LineStart, int LineEnd)? FindMarkerLine(string text, string marker, int from)
    {
        var start = from;
        while (start < text.Length)
        {
            var newlineIndex = text.IndexOf('\n', start);
            var lineEnd = newlineIndex < 0 ? text.Length : newlineIndex + 1;
            var line = text[start..(newlineIndex < 0 ? text.Length : newlineIndex)];
            if (string.Equals(line.TrimEnd(), marker, StringComparison.Ordinal))
            {
                return (start, lineEnd);
            }

            start = lineEnd;
        }

        return null;
    }
}
