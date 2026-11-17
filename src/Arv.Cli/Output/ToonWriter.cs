using System.Globalization;
using Arv.Cli.Output.Toon;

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

    internal ToonValue ToValue() => _text is null ? ToonValue.From(_number) : ToonValue.From(_text);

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
/// Writer for the fixed shapes of the agent commands: top-level fields and tabular arrays. Since 005
/// it is a facade over <see cref="ToonEncoder"/> (TOON spec v4.4): the document is encoded by the
/// full encoder and <see cref="ToString"/> appends one LF (owner decision OQ-2). The 002 API and its
/// output for valid input are unchanged; keys must still be bare TOON identifiers.
/// </summary>
public sealed class ToonWriter
{
    private readonly ToonObject _root = new();

    /// <summary>Writes <c>key: value</c> with a string value (quoted when required).</summary>
    public ToonWriter Field(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Add(key, ToonValue.From(value));
    }

    /// <summary>Writes <c>key: value</c> with an integer value.</summary>
    public ToonWriter Field(string key, long value) => Add(key, ToonValue.From(value));

    /// <summary>Writes <c>key: true</c> or <c>key: false</c>.</summary>
    public ToonWriter Field(string key, bool value) => Add(key, ToonValue.From(value));

    /// <summary>(005) Writes any TOON value under <paramref name="key"/>; the encoder picks its form.</summary>
    public ToonWriter Field(string key, ToonValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Add(key, value);
    }

    /// <summary>
    /// Writes a tabular array <c>name[N]{f1,f2}:</c> with one indented row per item, or
    /// <c>name: []</c> when there are no rows. Each row must have exactly one cell per field.
    /// </summary>
    public ToonWriter Table(string name, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<ToonCell>> rows)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(rows);
        ValidateKey(name);
        var array = new ToonArray();
        if (rows.Count > 0)
        {
            if (fields.Count == 0)
            {
                throw new ArgumentException("A non-empty table needs at least one field.", nameof(fields));
            }

            foreach (var field in fields)
            {
                ValidateKey(field);
            }

            foreach (var row in rows)
            {
                ArgumentNullException.ThrowIfNull(row, nameof(rows));
                if (row.Count != fields.Count)
                {
                    throw new ArgumentException(
                        $"Row has {row.Count.ToString(CultureInfo.InvariantCulture)} cells; expected {fields.Count.ToString(CultureInfo.InvariantCulture)}.",
                        nameof(rows));
                }

                var item = new ToonObject();
                for (var i = 0; i < row.Count; i++)
                {
                    item.Add(fields[i], row[i].ToValue());
                }

                array.Add(item);
            }
        }

        _root.Add(name, array);
        return this;
    }

    /// <summary>Returns the document written so far followed by one LF; empty when nothing was written.</summary>
    public override string ToString() => _root.Fields.Count == 0 ? string.Empty : ToonEncoder.Encode(_root) + "\n";

    private ToonWriter Add(string key, ToonValue value)
    {
        ValidateKey(key);
        _root.Add(key, value);
        return this;
    }

    /// <summary>Keys are fixed identifiers in arv: only bare TOON keys (§7.3) are accepted.</summary>
    private static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var valid = char.IsAsciiLetter(key[0]) || key[0] == '_';
        foreach (var c in key)
        {
            valid &= char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.';
        }

        if (!valid)
        {
            throw new ArgumentException($"Unsupported TOON key '{key}'.", nameof(key));
        }
    }

    /// <summary>Encodes a string value in a comma-delimited document (§7.2/§7.1).</summary>
    internal static string EncodeString(string value) => ToonEncoder.EncodeString(value, ',', isRoot: false);
}
