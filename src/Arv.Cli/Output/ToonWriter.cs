using System.Globalization;
using System.Text;

namespace Arv.Cli.Output;

/// <summary>A primitive cell of a TOON table: either a string or an integer.</summary>
public readonly struct ToonCell : IEquatable<ToonCell>
{
    private readonly string? _text;
    private readonly long _number;

    private ToonCell(string? text, long number)
    {
        _text = text;
        _number = number;
    }

    /// <summary>Creates a string cell (quoted when TOON requires it).</summary>
    public static ToonCell FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ToonCell(value, 0);
    }

    /// <summary>Creates an integer cell (always written bare).</summary>
    public static ToonCell FromInt64(long value) => new(null, value);

    /// <summary>Implicit conversion from a string.</summary>
    public static implicit operator ToonCell(string value) => FromString(value);

    /// <summary>Implicit conversion from an integer.</summary>
    public static implicit operator ToonCell(long value) => FromInt64(value);

    internal string Encode() =>
        _text is null ? _number.ToString(CultureInfo.InvariantCulture) : ToonWriter.EncodeString(_text);

    /// <inheritdoc />
    public bool Equals(ToonCell other) => string.Equals(_text, other._text, StringComparison.Ordinal) && _number == other._number;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ToonCell other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_text is null ? 0 : StringComparer.Ordinal.GetHashCode(_text), _number);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ToonCell left, ToonCell right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ToonCell left, ToonCell right) => !left.Equals(right);
}

/// <summary>
/// Minimal TOON (spec v4.4.0) writer for the shapes of plan §4.3: top-level primitive fields and
/// tabular arrays of primitive cells. Lines end with LF, including the last one.
/// </summary>
public sealed class ToonWriter
{
    private readonly StringBuilder _sb = new();

    /// <summary>Writes <c>key: value</c> with a string value (quoted when required).</summary>
    public ToonWriter Field(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Line(key, EncodeString(value));
    }

    /// <summary>Writes <c>key: value</c> with an integer value.</summary>
    public ToonWriter Field(string key, long value) => Line(key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Writes <c>key: true</c> or <c>key: false</c>.</summary>
    public ToonWriter Field(string key, bool value) => Line(key, value ? "true" : "false");

    /// <summary>
    /// Writes a tabular array <c>name[N]{f1,f2}:</c> with one indented row per item, or
    /// <c>name: []</c> when there are no rows. Each row must have exactly one cell per field.
    /// </summary>
    public ToonWriter Table(string name, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<ToonCell>> rows)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(rows);
        var encodedName = EncodeKey(name);
        if (rows.Count == 0)
        {
            _sb.Append(encodedName).Append(": []\n");
            return this;
        }

        if (fields.Count == 0)
        {
            throw new ArgumentException("A non-empty table needs at least one field.", nameof(fields));
        }

        _sb.Append(encodedName)
            .Append('[').Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append("]{");
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                _sb.Append(',');
            }

            _sb.Append(EncodeKey(fields[i]));
        }

        _sb.Append("}:\n");
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row, nameof(rows));
            if (row.Count != fields.Count)
            {
                throw new ArgumentException(
                    $"Row has {row.Count.ToString(CultureInfo.InvariantCulture)} cells; expected {fields.Count.ToString(CultureInfo.InvariantCulture)}.",
                    nameof(rows));
            }

            _sb.Append("  ");
            for (var i = 0; i < row.Count; i++)
            {
                if (i > 0)
                {
                    _sb.Append(',');
                }

                _sb.Append(row[i].Encode());
            }

            _sb.Append('\n');
        }

        return this;
    }

    /// <summary>Returns the document written so far.</summary>
    public override string ToString() => _sb.ToString();

    private ToonWriter Line(string key, string encodedValue)
    {
        _sb.Append(EncodeKey(key)).Append(": ").Append(encodedValue).Append('\n');
        return this;
    }

    /// <summary>Keys are fixed identifiers in arv; reject anything that would need quoting.</summary>
    private static string EncodeKey(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        foreach (var c in key)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.'))
            {
                throw new ArgumentException($"Unsupported TOON key '{key}'.", nameof(key));
            }
        }

        return key;
    }

    /// <summary>Encodes a string value: bare when safe (§7.2), otherwise quoted and escaped (§7.1).</summary>
    internal static string EncodeString(string value) => NeedsQuotes(value) ? Quote(value) : value;

    private static bool NeedsQuotes(string value)
    {
        if (value.Length == 0)
        {
            return true;
        }

        if (IsSpaceOrTab(value[0]) || IsSpaceOrTab(value[^1]))
        {
            return true;
        }

        if (value is "true" or "false" or "null")
        {
            return true;
        }

        if (value[0] is '-' or '#')
        {
            return true;
        }

        foreach (var c in value)
        {
            if (c is ':' or '"' or '\\' or '[' or ']' or '{' or '}' or ',' || c < 0x20)
            {
                return true;
            }
        }

        return LooksNumeric(value);
    }

    private static bool IsSpaceOrTab(char c) => c is ' ' or '\t';

    /// <summary>Matches <c>^[+-]?[0-9]+(\.[0-9]+)?(e[+-]?[0-9]+)?$</c>, case-insensitive.</summary>
    private static bool LooksNumeric(string s)
    {
        var i = 0;
        if (s[i] is '+' or '-')
        {
            i++;
        }

        if (!Digits(s, ref i))
        {
            return false;
        }

        if (i < s.Length && s[i] == '.')
        {
            i++;
            if (!Digits(s, ref i))
            {
                return false;
            }
        }

        if (i < s.Length && s[i] is 'e' or 'E')
        {
            i++;
            if (i < s.Length && s[i] is '+' or '-')
            {
                i++;
            }

            if (!Digits(s, ref i))
            {
                return false;
            }
        }

        return i == s.Length;
    }

    private static bool Digits(string s, ref int i)
    {
        var start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
        {
            i++;
        }

        return i > start;
    }

    private static string Quote(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
