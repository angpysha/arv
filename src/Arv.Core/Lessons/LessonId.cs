using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Arv.Core.Lessons;

/// <summary>
/// Lesson identifier: the file name of <c>.arv/lessons/&lt;id&gt;.md</c> without the extension
/// (specs/007-lessons/research.md R-SLUG-1). Format <c>^[a-z0-9]+(-[a-z0-9]+)*$</c>, at most
/// <see cref="MaxLength"/> characters; uniqueness is case-insensitive (<see cref="StringComparison.OrdinalIgnoreCase"/>).
/// </summary>
public static class LessonId
{
    /// <summary>Longest slug produced from a title, leaving room for a <c>-N</c> suffix.</summary>
    public const int MaxSlugLength = 60;

    /// <summary>Longest accepted identifier (slug plus uniqueness suffix).</summary>
    public const int MaxLength = 64;

    private const int MinSlugLength = 3;
    private const string FallbackPrefix = "lesson-";
    private const int FallbackHashChars = 8;

    private static readonly string[] ReservedWindowsNames =
    [
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];

    /// <summary>
    /// Builds a slug from a lesson title: Latin diacritics are stripped, ASCII letters lowercased, every run of
    /// other characters becomes one <c>-</c>, the result is cut to <see cref="MaxSlugLength"/> at a word boundary
    /// where possible. A slug shorter than 3 characters (e.g. a Cyrillic-only title) becomes
    /// <c>lesson-</c> plus the first 8 hex characters of SHA-256 over the UTF-8 trimmed title.
    /// Does not check reserved names or collisions; see <see cref="MakeUnique"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The title is null, empty or whitespace.</exception>
    public static string FromTitle(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var trimmed = title.Trim();
        var slug = Truncate(Slugify(trimmed));
        if (slug.Length >= MinSlugLength)
        {
            return slug;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        return FallbackPrefix + Convert.ToHexStringLower(hash)[..FallbackHashChars];
    }

    /// <summary>True when <paramref name="id"/> matches <c>^[a-z0-9]+(-[a-z0-9]+)*$</c> and is 1..64 characters long.</summary>
    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxLength)
        {
            return false;
        }

        var previousWasDash = true; // rejects a leading '-'
        foreach (var c in id)
        {
            if (c == '-')
            {
                if (previousWasDash)
                {
                    return false;
                }

                previousWasDash = true;
            }
            else if (IsSlugChar(c))
            {
                previousWasDash = false;
            }
            else
            {
                return false;
            }
        }

        return !previousWasDash; // rejects a trailing '-'
    }

    /// <summary>True for Windows device names (<c>con</c>, <c>prn</c>, <c>aux</c>, <c>nul</c>, <c>com1</c>..<c>com9</c>, <c>lpt1</c>..<c>lpt9</c>), ignoring case.</summary>
    public static bool IsReservedWindowsName(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        foreach (var name in ReservedWindowsNames)
        {
            if (string.Equals(id, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <paramref name="id"/> when it is not reserved and not taken (case-insensitive) by
    /// <paramref name="existing"/>; otherwise the first free of <c>id-2</c>, <c>id-3</c>, … The result is at most
    /// <see cref="MaxLength"/> characters: a base too long for the suffix is shortened.
    /// </summary>
    public static string MakeUnique(string id, IEnumerable<string> existing)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(existing);

        var taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        if (!IsReservedWindowsName(id) && !taken.Contains(id))
        {
            return id;
        }

        for (var n = 2; ; n++)
        {
            var suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
            var baseId = id.Length + suffix.Length > MaxLength
                ? id[..(MaxLength - suffix.Length)].TrimEnd('-')
                : id;
            var candidate = baseId + suffix;
            if (!IsReservedWindowsName(candidate) && !taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private static string Slugify(string title)
    {
        var decomposed = title.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var pendingDash = false;
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (c is >= 'A' and <= 'Z' || IsSlugChar(c))
            {
                if (pendingDash && sb.Length > 0)
                {
                    sb.Append('-');
                }

                pendingDash = false;
                sb.Append(c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c);
            }
            else
            {
                pendingDash = true;
            }
        }

        return sb.ToString();
    }

    private static string Truncate(string slug)
    {
        if (slug.Length <= MaxSlugLength)
        {
            return slug;
        }

        // The cut already falls on a word boundary when the next character is '-'.
        if (slug[MaxSlugLength] == '-')
        {
            return slug[..MaxSlugLength];
        }

        var cut = slug[..MaxSlugLength];
        var lastDash = cut.LastIndexOf('-');
        if (lastDash >= MinSlugLength)
        {
            cut = cut[..lastDash];
        }

        return cut.TrimEnd('-');
    }

    private static bool IsSlugChar(char c) => c is >= 'a' and <= 'z' or >= '0' and <= '9';
}
