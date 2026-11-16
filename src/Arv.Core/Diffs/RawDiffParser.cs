using System.Globalization;
using System.Text;

namespace Arv.Core.Diffs;

/// <summary>One file from <c>diff-tree --raw --numstat -z</c>, with its numstat counters.</summary>
internal sealed record RawDiffEntry
{
    public required FileChangeStatus Status { get; init; }

    /// <summary>New-side path; the old path for a deleted file.</summary>
    public required string Path { get; init; }

    /// <summary>Source path of a rename; null otherwise.</summary>
    public string? OldPath { get; init; }

    /// <summary>Null when the side does not exist (git prints <c>000000</c>).</summary>
    public string? OldMode { get; init; }

    public string? NewMode { get; init; }

    /// <summary>Rename similarity (<c>R094</c> → 94); null for other statuses.</summary>
    public int? Similarity { get; init; }

    /// <summary>
    /// Git status <c>T</c> (mapped to <see cref="FileChangeStatus.Modified"/>). The <c>-p</c> output
    /// has two sections for it (deleted file, then new file) while raw and numstat have one record.
    /// </summary>
    public bool IsTypeChange { get; init; }

    /// <summary>numstat <c>-\t-</c>.</summary>
    public bool IsBinary { get; init; }

    public int Added { get; init; }

    public int Deleted { get; init; }
}

/// <summary>
/// Parses the bytes of <c>git -c core.quotepath=off diff-tree -r -z -M -l0 --raw --numstat A B</c>
/// (R-DIFF-1). All raw records come first, then the numstat records in the same order:
/// <list type="bullet">
/// <item><c>:&lt;oldmode&gt; &lt;newmode&gt; &lt;oldsha&gt; &lt;newsha&gt; &lt;status&gt;\0&lt;path&gt;\0</c>, renames <c>…R&lt;score&gt;\0&lt;src&gt;\0&lt;dst&gt;\0</c>;</item>
/// <item><c>&lt;added&gt;\t&lt;deleted&gt;\t&lt;path&gt;\0</c>, renames <c>&lt;added&gt;\t&lt;deleted&gt;\t\0&lt;src&gt;\0&lt;dst&gt;\0</c>, binary <c>-\t-</c>.</item>
/// </list>
/// Paths are raw UTF-8 (decoded with replacement) and may contain spaces and tabs.
/// Malformed input throws <see cref="ArvException"/>.
/// </summary>
internal static class RawDiffParser
{
    private const string NoMode = "000000";

    public static IReadOnlyList<RawDiffEntry> Parse(ReadOnlySpan<byte> data)
    {
        var tokens = Split(data);
        var pos = 0;
        var entries = new List<RawDiffEntry>();

        while (pos < tokens.Count && tokens[pos].StartsWith(':'))
        {
            entries.Add(ParseRaw(tokens, ref pos));
        }

        for (var i = 0; i < entries.Count; i++)
        {
            entries[i] = ApplyNumstat(entries[i], tokens, ref pos);
        }

        if (pos != tokens.Count)
        {
            throw Malformed("unexpected trailing records");
        }

        return entries;
    }

    private static List<string> Split(ReadOnlySpan<byte> data)
    {
        var tokens = new List<string>();
        while (!data.IsEmpty)
        {
            var end = data.IndexOf((byte)0);
            if (end < 0)
            {
                throw Malformed("record is not NUL-terminated");
            }

            tokens.Add(Encoding.UTF8.GetString(data[..end]));
            data = data[(end + 1)..];
        }

        return tokens;
    }

    private static RawDiffEntry ParseRaw(List<string> tokens, ref int pos)
    {
        // ":100644 100644 <sha> <sha> M"
        var header = tokens[pos++];
        var fields = header[1..].Split(' ');
        if (fields.Length != 5 || fields[4].Length == 0)
        {
            throw Malformed($"bad raw record '{header}'");
        }

        var oldMode = fields[0] == NoMode ? null : fields[0];
        var newMode = fields[1] == NoMode ? null : fields[1];
        var status = fields[4];

        switch (status[0])
        {
            case 'A' when status.Length == 1:
                return new RawDiffEntry { Status = FileChangeStatus.Added, Path = NextPath(tokens, ref pos), OldMode = oldMode, NewMode = newMode };
            case 'D' when status.Length == 1:
                return new RawDiffEntry { Status = FileChangeStatus.Deleted, Path = NextPath(tokens, ref pos), OldMode = oldMode, NewMode = newMode };
            case 'M' when status.Length == 1:
                return new RawDiffEntry { Status = FileChangeStatus.Modified, Path = NextPath(tokens, ref pos), OldMode = oldMode, NewMode = newMode };
            case 'T' when status.Length == 1:
                return new RawDiffEntry { Status = FileChangeStatus.Modified, Path = NextPath(tokens, ref pos), OldMode = oldMode, NewMode = newMode, IsTypeChange = true };
            case 'R':
                if (!int.TryParse(status.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var score))
                {
                    throw Malformed($"bad rename status '{status}'");
                }

                var source = NextPath(tokens, ref pos);
                var target = NextPath(tokens, ref pos);
                return new RawDiffEntry
                {
                    Status = FileChangeStatus.Renamed,
                    Path = target,
                    OldPath = source,
                    OldMode = oldMode,
                    NewMode = newMode,
                    Similarity = score,
                };
            default:
                throw Malformed($"unsupported status '{status}'");
        }
    }

    private static RawDiffEntry ApplyNumstat(RawDiffEntry entry, List<string> tokens, ref int pos)
    {
        if (pos >= tokens.Count)
        {
            throw Malformed("missing numstat record");
        }

        // "<added>\t<deleted>\t<path>" (path may contain tabs) or "<added>\t<deleted>\t" + src + dst.
        var record = tokens[pos++];
        var tab1 = record.IndexOf('\t', StringComparison.Ordinal);
        var tab2 = tab1 < 0 ? -1 : record.IndexOf('\t', tab1 + 1);
        if (tab2 < 0)
        {
            throw Malformed($"bad numstat record '{record}'");
        }

        var added = record[..tab1];
        var deleted = record[(tab1 + 1)..tab2];
        var path = record[(tab2 + 1)..];

        bool pathsMatch;
        if (entry.Status == FileChangeStatus.Renamed)
        {
            var source = path.Length == 0 ? NextPath(tokens, ref pos) : null;
            var target = path.Length == 0 ? NextPath(tokens, ref pos) : null;
            pathsMatch = source == entry.OldPath && target == entry.Path;
        }
        else
        {
            pathsMatch = path == entry.Path;
        }

        if (!pathsMatch)
        {
            throw Malformed($"numstat record does not match '{entry.Path}'");
        }

        if (added == "-" && deleted == "-")
        {
            return entry with { IsBinary = true, Added = 0, Deleted = 0 };
        }

        return entry with { Added = ParseCount(added), Deleted = ParseCount(deleted) };
    }

    private static int ParseCount(string s) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Malformed($"bad numstat counter '{s}'");

    private static string NextPath(List<string> tokens, ref int pos)
    {
        if (pos >= tokens.Count || tokens[pos].Length == 0)
        {
            throw Malformed("missing path");
        }

        return tokens[pos++];
    }

    private static ArvException Malformed(string detail) => new($"unexpected git diff-tree output: {detail}");
}
