using System.Globalization;
using System.Text;

namespace Arv.Core.Diffs;

/// <summary>One <c>diff --git</c> section of a patch, in patch order.</summary>
internal sealed record PatchSection
{
    /// <summary>Byte length of the whole section, from <c>diff --git </c> up to the next section.</summary>
    public required int ByteLength { get; init; }

    /// <summary><c>Binary files … differ</c> (or <c>GIT binary patch</c>); no hunks.</summary>
    public bool IsBinary { get; init; }

    /// <summary>Header has <c>new file mode</c>.</summary>
    public bool IsNewFile { get; init; }

    /// <summary>Header has <c>deleted file mode</c>.</summary>
    public bool IsDeletedFile { get; init; }

    /// <summary><see cref="ByteLength"/> &gt; <see cref="DiffLimits.MaxPatchBytes"/>; hunks are not parsed.</summary>
    public bool IsTooLarge { get; init; }

    public required IReadOnlyList<DiffHunk> Hunks { get; init; }
}

/// <summary>
/// Parses the bytes of <c>git diff-tree -r -M -l0 -p --no-color --no-ext-diff --no-textconv --unified=3 A B</c>
/// (R-DIFF-1). The patch is split into sections on lines starting with <c>diff --git </c>; paths in
/// section headers are ignored (they may be C-quoted), DiffEngine matches sections to raw records
/// by order. Hunk bodies are consumed by the header counts, so content such as <c>--- x</c> is safe.
/// Text is decoded as UTF-8 with replacement; a '\r' before '\n' stays in the line text.
/// Malformed input throws <see cref="ArvException"/>.
/// </summary>
internal static class PatchParser
{
    private static ReadOnlySpan<byte> SectionStart => "diff --git "u8;

    private static ReadOnlySpan<byte> HunkStart => "@@ -"u8;

    public static IReadOnlyList<PatchSection> Parse(ReadOnlySpan<byte> patch)
    {
        var lines = SplitLines(patch);
        var sections = new List<PatchSection>();

        var first = 0;
        while (first < lines.Count && !Line(patch, lines[first]).StartsWith(SectionStart))
        {
            first++;
        }

        if (first != 0)
        {
            throw Malformed("data before the first 'diff --git' line");
        }

        var i = 0;
        while (i < lines.Count)
        {
            var end = i + 1;
            while (end < lines.Count && !Line(patch, lines[end]).StartsWith(SectionStart))
            {
                end++;
            }

            sections.Add(ParseSection(patch, lines, i, end));
            i = end;
        }

        return sections;
    }

    private static PatchSection ParseSection(ReadOnlySpan<byte> patch, List<Range> lines, int from, int to)
    {
        var start = lines[from].Start.Value;
        var stop = to < lines.Count ? lines[to].Start.Value : patch.Length;
        var byteLength = stop - start;

        var isBinary = false;
        var isNew = false;
        var isDeleted = false;

        var i = from + 1;
        for (; i < to; i++)
        {
            var line = Line(patch, lines[i]);
            if (line.StartsWith(HunkStart))
            {
                break;
            }

            if (line.StartsWith("new file mode "u8))
            {
                isNew = true;
            }
            else if (line.StartsWith("deleted file mode "u8))
            {
                isDeleted = true;
            }
            else if ((line.StartsWith("Binary files "u8) && line.EndsWith(" differ"u8)) || line.SequenceEqual("GIT binary patch"u8))
            {
                isBinary = true;
            }
        }

        var tooLarge = byteLength > DiffLimits.MaxPatchBytes;
        var hunks = new List<DiffHunk>();
        if (!tooLarge && !isBinary)
        {
            while (i < to)
            {
                hunks.Add(ParseHunk(patch, lines, ref i, to));
            }
        }

        return new PatchSection
        {
            ByteLength = byteLength,
            IsBinary = isBinary,
            IsNewFile = isNew,
            IsDeletedFile = isDeleted,
            IsTooLarge = tooLarge,
            Hunks = hunks,
        };
    }

    private static DiffHunk ParseHunk(ReadOnlySpan<byte> patch, List<Range> lines, ref int i, int to)
    {
        var headerLine = Line(patch, lines[i++]);
        var (oldStart, oldCount, newStart, newCount, header) = ParseHunkHeader(headerLine);

        // Capacity from the lines actually present, not from (possibly corrupt) header counts.
        var result = new List<DiffLine>(to - i);
        int oldLeft = oldCount, newLeft = newCount;
        int oldNo = oldStart, newNo = newStart;

        while (oldLeft > 0 || newLeft > 0 || (i < to && IsNoNewlineMarker(Line(patch, lines[i]))))
        {
            if (i >= to)
            {
                throw Malformed("hunk is shorter than its header says");
            }

            var line = Line(patch, lines[i++]);
            var prefix = line.IsEmpty ? (byte)0 : line[0];
            switch (prefix)
            {
                case (byte)' ' when oldLeft > 0 && newLeft > 0:
                    result.Add(new DiffLine { Kind = DiffLineKind.Context, OldLine = oldNo++, NewLine = newNo++, Text = Decode(line[1..]) });
                    oldLeft--;
                    newLeft--;
                    break;
                case (byte)'-' when oldLeft > 0:
                    result.Add(new DiffLine { Kind = DiffLineKind.Deleted, OldLine = oldNo++, Text = Decode(line[1..]) });
                    oldLeft--;
                    break;
                case (byte)'+' when newLeft > 0:
                    result.Add(new DiffLine { Kind = DiffLineKind.Added, NewLine = newNo++, Text = Decode(line[1..]) });
                    newLeft--;
                    break;
                case (byte)'\\' when result.Count > 0:
                    result[^1] = result[^1] with { NoNewlineAtEnd = true };
                    break;
                default:
                    throw Malformed("unexpected line in hunk");
            }
        }

        if (i < to && !Line(patch, lines[i]).StartsWith(HunkStart))
        {
            throw Malformed("unexpected line after hunk");
        }

        return new DiffHunk
        {
            OldStart = oldStart,
            OldCount = oldCount,
            NewStart = newStart,
            NewCount = newCount,
            Header = header,
            Lines = result,
        };
    }

    private static bool IsNoNewlineMarker(ReadOnlySpan<byte> line) => !line.IsEmpty && line[0] == (byte)'\\';

    /// <summary><c>@@ -a[,b] +c[,d] @@[ header]</c>; omitted counts are 1.</summary>
    private static (int OldStart, int OldCount, int NewStart, int NewCount, string Header) ParseHunkHeader(ReadOnlySpan<byte> line)
    {
        var rest = line[HunkStart.Length..];
        var space = rest.IndexOf((byte)' ');
        if (space < 0)
        {
            throw Malformed("bad hunk header");
        }

        var (oldStart, oldCount) = ParseRange(rest[..space]);
        rest = rest[(space + 1)..];
        if (rest.IsEmpty || rest[0] != (byte)'+')
        {
            throw Malformed("bad hunk header");
        }

        rest = rest[1..];
        space = rest.IndexOf((byte)' ');
        if (space < 0)
        {
            throw Malformed("bad hunk header");
        }

        var (newStart, newCount) = ParseRange(rest[..space]);
        rest = rest[(space + 1)..];
        if (!rest.StartsWith("@@"u8))
        {
            throw Malformed("bad hunk header");
        }

        rest = rest[2..];
        if (!rest.IsEmpty && rest[0] == (byte)' ')
        {
            rest = rest[1..];
        }

        return (oldStart, oldCount, newStart, newCount, Decode(rest));
    }

    private static (int Start, int Count) ParseRange(ReadOnlySpan<byte> range)
    {
        var comma = range.IndexOf((byte)',');
        var start = ParseInt(comma < 0 ? range : range[..comma]);
        var count = comma < 0 ? 1 : ParseInt(range[(comma + 1)..]);
        return (start, count);
    }

    private static int ParseInt(ReadOnlySpan<byte> digits)
    {
        if (digits.IsEmpty)
        {
            throw Malformed("bad hunk header");
        }

        foreach (var b in digits)
        {
            if (b is < (byte)'0' or > (byte)'9')
            {
                throw Malformed("bad hunk header");
            }
        }

        return int.TryParse(Encoding.ASCII.GetString(digits), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Malformed("bad hunk header");
    }

    /// <summary>Line ranges without the terminating '\n' (a '\r' before it is kept).</summary>
    private static List<Range> SplitLines(ReadOnlySpan<byte> data)
    {
        var lines = new List<Range>();
        var start = 0;
        while (start < data.Length)
        {
            var nl = data[start..].IndexOf((byte)'\n');
            if (nl < 0)
            {
                lines.Add(new Range(start, data.Length));
                break;
            }

            lines.Add(new Range(start, start + nl));
            start += nl + 1;
        }

        return lines;
    }

    private static ReadOnlySpan<byte> Line(ReadOnlySpan<byte> data, Range range) => data[range];

    private static string Decode(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes);

    private static ArvException Malformed(string detail) => new($"unexpected git diff-tree patch output: {detail}");
}
