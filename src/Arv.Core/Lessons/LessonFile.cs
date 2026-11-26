using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Arv.Core.Reviews;

namespace Arv.Core.Lessons;

/// <summary>
/// The parsed form of a lesson file (specs/007-lessons/contracts/lesson-file.md).
/// <see cref="Body"/> uses LF and has blank lines trimmed at both ends; <see cref="OccurrenceLines"/>
/// holds every <c>- </c> list line of the last <c>## Occurrences</c> section, raw and in order, whether
/// it parsed or not; <see cref="Occurrences"/> only the parsed ones.
/// </summary>
public sealed record LessonFileModel(
    string Title,
    int Count,
    string Created,
    string Updated,
    IReadOnlyList<KeyValuePair<string, string>> ExtraHeaders,
    string Body,
    IReadOnlyList<LessonOccurrence> Occurrences,
    IReadOnlyList<string> OccurrenceLines);

/// <summary>Reads and writes lesson files without a YAML library (research R-FILE-1).</summary>
public static class LessonFile
{
    private const string Fence = "---";
    private const string OccurrencesHeading = "## Occurrences";
    private const string ListPrefix = "- ";
    private const int StoreKeyLength = 12;

    /// <summary>Parses a lesson file; <paramref name="error"/> is a short English reason when the file is damaged.</summary>
    public static bool TryParse(
        string text,
        [NotNullWhen(true)] out LessonFileModel? model,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        model = null;

        var lines = SplitLines(text);
        if (lines.Length == 0 || !string.Equals(lines[0], Fence, StringComparison.Ordinal))
        {
            error = "missing front matter";
            return false;
        }

        var close = -1;
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.Equals(lines[i], Fence, StringComparison.Ordinal))
            {
                close = i;
                break;
            }
        }

        if (close < 0)
        {
            error = "unterminated front matter";
            return false;
        }

        string? title = null;
        string? countText = null;
        string? created = null;
        string? updated = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var extras = new List<KeyValuePair<string, string>>();
        for (var i = 1; i < close; i++)
        {
            if (!TryParseHeaderLine(lines[i], out var key, out var value))
            {
                error = "malformed front matter line " + (i + 1).ToString(CultureInfo.InvariantCulture);
                return false;
            }

            if (!seen.Add(key))
            {
                error = "duplicate key '" + key + "'";
                return false;
            }

            switch (key)
            {
                case "title":
                    title = value;
                    break;
                case "count":
                    countText = value;
                    break;
                case "created":
                    created = value;
                    break;
                case "updated":
                    updated = value;
                    break;
                default:
                    extras.Add(new KeyValuePair<string, string>(key, value));
                    break;
            }
        }

        if (string.IsNullOrEmpty(title))
        {
            error = "missing title";
            return false;
        }

        if (countText is null)
        {
            error = "missing count";
            return false;
        }

        if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1)
        {
            error = "invalid count '" + countText + "'";
            return false;
        }

        var heading = -1;
        for (var i = lines.Length - 1; i > close; i--)
        {
            if (string.Equals(lines[i], OccurrencesHeading, StringComparison.Ordinal))
            {
                heading = i;
                break;
            }
        }

        var bodyEnd = heading < 0 ? lines.Length : heading;
        var body = JoinTrimmed(lines, close + 1, bodyEnd);

        var occurrenceLines = new List<string>();
        var occurrences = new List<LessonOccurrence>();
        if (heading >= 0)
        {
            for (var i = heading + 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (!line.StartsWith(ListPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                occurrenceLines.Add(line);
                if (TryParseOccurrence(line, out var occurrence))
                {
                    occurrences.Add(occurrence);
                }
            }
        }

        model = new LessonFileModel(
            title,
            count,
            created ?? string.Empty,
            updated ?? string.Empty,
            extras,
            body,
            occurrences,
            occurrenceLines);
        error = null;
        return true;
    }

    /// <summary>Writes the file text: UTF-8 without BOM is the caller's encoding; LF only; ends with one <c>\n</c>.</summary>
    public static string Render(LessonFileModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var sb = new StringBuilder();
        sb.Append(Fence).Append('\n');
        AppendHeader(sb, "title", model.Title);
        AppendHeader(sb, "count", model.Count.ToString(CultureInfo.InvariantCulture));
        AppendHeader(sb, "created", model.Created);
        AppendHeader(sb, "updated", model.Updated);
        foreach (var (key, value) in model.ExtraHeaders)
        {
            AppendHeader(sb, key, value);
        }

        sb.Append(Fence).Append("\n\n");
        if (model.Body.Length > 0)
        {
            sb.Append(model.Body).Append("\n\n");
        }

        sb.Append(OccurrencesHeading).Append('\n');
        if (model.OccurrenceLines.Count > 0)
        {
            sb.Append('\n');
            foreach (var line in model.OccurrenceLines)
            {
                sb.Append(line).Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>A new lesson (approval <c>new</c>): count 1, created = updated = the occurrence date.</summary>
    public static LessonFileModel CreateNew(string title, string body, LessonOccurrence first)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(first);

        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length == 0 || trimmedTitle.Contains('\n', StringComparison.Ordinal) || trimmedTitle.Contains('\r', StringComparison.Ordinal))
        {
            throw new ArgumentException("Lesson title must be a non-empty single line.", nameof(title));
        }

        var normalizedBody = JoinTrimmed(SplitLines(body), 0, null);
        if (normalizedBody.Length == 0)
        {
            throw new ArgumentException("Lesson body must not be empty.", nameof(body));
        }

        var line = FormatOccurrence(first);
        return new LessonFileModel(
            trimmedTitle,
            1,
            first.Date,
            first.Date,
            [],
            normalizedBody,
            [first],
            [line]);
    }

    /// <summary>A repeat (approval <c>repeat</c>): count + 1, updated = the occurrence date, one line appended; the rest unchanged.</summary>
    public static LessonFileModel AddOccurrence(LessonFileModel model, LessonOccurrence occurrence)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(occurrence);

        return model with
        {
            Count = checked(model.Count + 1),

            // An absent created is read as empty and filled on the next write (contract rule 2).
            Created = model.Created.Length == 0 ? occurrence.Date : model.Created,
            Updated = occurrence.Date,
            Occurrences = [.. model.Occurrences, occurrence],
            OccurrenceLines = [.. model.OccurrenceLines, FormatOccurrence(occurrence)],
        };
    }

    /// <summary><c>- &lt;date&gt; &lt;store_key&gt;/&lt;r_n&gt;/&lt;t_n&gt; &lt;branch&gt; &lt;file&gt;:&lt;N or N-M&gt;</c>.</summary>
    public static string FormatOccurrence(LessonOccurrence o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var lines = o.LineStart == o.LineEnd
            ? o.LineStart.ToString(CultureInfo.InvariantCulture)
            : o.LineStart.ToString(CultureInfo.InvariantCulture) + "-" + o.LineEnd.ToString(CultureInfo.InvariantCulture);
        return ListPrefix + o.Date + " " + o.StoreKey + "/" + o.Review.Format() + "/" + o.Thread.Format()
            + " " + o.Branch + " " + o.File + ":" + lines;
    }

    /// <summary>Parses one list line of the occurrences section; false when it does not follow the contract.</summary>
    public static bool TryParseOccurrence(string line, [NotNullWhen(true)] out LessonOccurrence? occurrence)
    {
        occurrence = null;
        if (line is null || !line.StartsWith(ListPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = line.AsSpan(ListPrefix.Length).TrimEnd();

        if (!TakeToken(ref rest, out var date) || !IsDate(date))
        {
            return false;
        }

        if (!TakeToken(ref rest, out var keyPath))
        {
            return false;
        }

        var firstSlash = keyPath.IndexOf('/');
        if (firstSlash < 0)
        {
            return false;
        }

        var storeKey = keyPath[..firstSlash];
        var afterKey = keyPath[(firstSlash + 1)..];
        var secondSlash = afterKey.IndexOf('/');
        if (secondSlash < 0 || !IsStoreKey(storeKey)
            || !ReviewId.TryParse(afterKey[..secondSlash].ToString(), out var review)
            || !ThreadId.TryParse(afterKey[(secondSlash + 1)..].ToString(), out var thread))
        {
            return false;
        }

        if (!TakeToken(ref rest, out var branch))
        {
            return false;
        }

        var colon = rest.LastIndexOf(':');
        if (colon <= 0)
        {
            return false;
        }

        var file = rest[..colon];
        if (!TryParseLines(rest[(colon + 1)..], out var start, out var end))
        {
            return false;
        }

        occurrence = new LessonOccurrence(
            date.ToString(),
            storeKey.ToString(),
            review,
            thread,
            branch.ToString(),
            file.ToString(),
            start,
            end);
        return true;
    }

    /// <summary>True when the file already records this store key, review and thread (idempotency, R-ATOMIC-1).</summary>
    public static bool HasOccurrence(LessonFileModel model, string storeKey, ReviewId review, ThreadId thread)
    {
        ArgumentNullException.ThrowIfNull(model);
        foreach (var o in model.Occurrences)
        {
            if (string.Equals(o.StoreKey, storeKey, StringComparison.Ordinal) && o.Review == review && o.Thread == thread)
            {
                return true;
            }
        }

        return false;
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length > 0 && text[0] == '﻿')
        {
            text = text[1..];
        }

        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (text.Length == 0)
        {
            return [];
        }

        var lines = text.Split('\n');

        // A trailing newline ends the last line; it does not start an empty one.
        return text.EndsWith('\n') ? lines[..^1] : lines;
    }

    private static string JoinTrimmed(string[] lines, int start, int? endExclusive)
    {
        var end = endExclusive ?? lines.Length;
        while (start < end && string.IsNullOrWhiteSpace(lines[start]))
        {
            start++;
        }

        while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }

        return string.Join('\n', lines, start, end - start);
    }

    private static bool TryParseHeaderLine(string line, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;
        var colon = line.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return false;
        }

        foreach (var c in line.AsSpan(0, colon))
        {
            if (c is not ((>= 'a' and <= 'z') or '_'))
            {
                return false;
            }
        }

        if (colon + 1 < line.Length && line[colon + 1] != ' ')
        {
            return false;
        }

        key = line[..colon];
        value = colon + 2 <= line.Length ? line[(colon + 2)..].Trim() : string.Empty;
        return true;
    }

    private static void AppendHeader(StringBuilder sb, string key, string value)
    {
        sb.Append(key).Append(':');
        if (value.Length > 0)
        {
            sb.Append(' ').Append(value);
        }

        sb.Append('\n');
    }

    private static bool TakeToken(ref ReadOnlySpan<char> rest, out ReadOnlySpan<char> token)
    {
        var space = rest.IndexOf(' ');
        if (space <= 0)
        {
            token = default;
            return false;
        }

        token = rest[..space];
        rest = rest[(space + 1)..];
        return true;
    }

    private static bool IsDate(ReadOnlySpan<char> s)
    {
        if (s.Length != 10 || s[4] != '-' || s[7] != '-')
        {
            return false;
        }

        for (var i = 0; i < s.Length; i++)
        {
            if (i is 4 or 7)
            {
                continue;
            }

            if (s[i] is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsStoreKey(ReadOnlySpan<char> s)
    {
        if (s.Length != StoreKeyLength)
        {
            return false;
        }

        foreach (var c in s)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseLines(ReadOnlySpan<char> s, out int start, out int end)
    {
        end = 0;
        var dash = s.IndexOf('-');
        if (dash < 0)
        {
            if (!TryParsePositive(s, out start))
            {
                return false;
            }

            end = start;
            return true;
        }

        return TryParsePositive(s[..dash], out start)
            && TryParsePositive(s[(dash + 1)..], out end)
            && end >= start;
    }

    private static bool TryParsePositive(ReadOnlySpan<char> s, out int value)
    {
        value = 0;
        if (s.Length == 0)
        {
            return false;
        }

        foreach (var c in s)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }
}
