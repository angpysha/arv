using System.Globalization;

namespace Arv.Core;

/// <summary>Timestamps stored in the database: ISO 8601, UTC, milliseconds, <c>Z</c> suffix (FR-018a).</summary>
public static class UtcTimestamp
{
    public const string Pattern = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public static string Now() => Format(DateTimeOffset.UtcNow);

    public static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString(Pattern, CultureInfo.InvariantCulture);
}
