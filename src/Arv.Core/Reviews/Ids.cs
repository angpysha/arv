using System.Globalization;

namespace Arv.Core.Reviews;

/// <summary>Review identifier, formatted as <c>r_&lt;n&gt;</c> (FR-032, <c>^r_[1-9][0-9]{0,18}$</c>).</summary>
public readonly record struct ReviewId(long Value)
{
    private const string Prefix = "r_";

    public string Format() => Prefix + Value.ToString(CultureInfo.InvariantCulture);

    public override string ToString() => Format();

    /// <summary>Parses <c>r_&lt;n&gt;</c> ordinally; rejects leading zeros, other casing, whitespace and overflow.</summary>
    public static bool TryParse(string? s, out ReviewId id)
    {
        var ok = IdParser.TryParse(s, Prefix, out var value);
        id = new ReviewId(value);
        return ok;
    }
}

/// <summary>Thread identifier, formatted as <c>t&lt;n&gt;</c> (FR-032, <c>^t[1-9][0-9]{0,18}$</c>).</summary>
public readonly record struct ThreadId(long Value)
{
    private const string Prefix = "t";

    public string Format() => Prefix + Value.ToString(CultureInfo.InvariantCulture);

    public override string ToString() => Format();

    /// <summary>Parses <c>t&lt;n&gt;</c> ordinally; rejects leading zeros, other casing, whitespace and overflow.</summary>
    public static bool TryParse(string? s, out ThreadId id)
    {
        var ok = IdParser.TryParse(s, Prefix, out var value);
        id = new ThreadId(value);
        return ok;
    }
}

internal static class IdParser
{
    private const int MaxDigits = 19;

    public static bool TryParse(string? s, string prefix, out long value)
    {
        value = 0;
        if (s is null || !s.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var digits = s.AsSpan(prefix.Length);
        if (digits.Length is 0 or > MaxDigits || digits[0] is < '1' or > '9')
        {
            return false;
        }

        foreach (var c in digits)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        // 19 digits can exceed long.MaxValue; TryParse reports that as false instead of throwing.
        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }
}
