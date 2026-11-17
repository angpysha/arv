namespace Arv.Cli.Output.Toon;

/// <summary>
/// A value of the TOON data model (spec v4.4 §1.6, §2): a primitive, an object or an array.
/// The hierarchy is closed: <see cref="ToonPrimitive"/>, <see cref="ToonObject"/>, <see cref="ToonArray"/>.
/// </summary>
public abstract class ToonValue
{
    private protected ToonValue()
    {
    }

    /// <summary>The <c>null</c> primitive.</summary>
    public static ToonValue Null => ToonPrimitive.NullInstance;

    /// <summary>A boolean primitive.</summary>
    public static ToonValue From(bool value) => value ? ToonPrimitive.TrueInstance : ToonPrimitive.FalseInstance;

    /// <summary>An integer primitive.</summary>
    public static ToonValue From(long value) => new ToonPrimitive(ToonPrimitiveKind.Integer, value, 0, null);

    /// <summary>A number primitive; NaN and ±Infinity become <c>null</c> and -0 becomes 0 (§3, §2).</summary>
    public static ToonValue From(double value)
    {
        if (!double.IsFinite(value))
        {
            return ToonPrimitive.NullInstance;
        }

        return new ToonPrimitive(ToonPrimitiveKind.Double, 0, value == 0 ? 0d : value, null);
    }

    /// <summary>A string primitive. Unpaired surrogates are rejected when the value is encoded (§3).</summary>
    public static ToonValue From(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ToonPrimitive(ToonPrimitiveKind.String, 0, 0, value);
    }
}

/// <summary>The kind of a <see cref="ToonPrimitive"/>.</summary>
public enum ToonPrimitiveKind
{
    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>A 64-bit integer.</summary>
    Integer,

    /// <summary>A finite double (never -0).</summary>
    Double,

    /// <summary>A string.</summary>
    String,
}

/// <summary>A primitive: string, number, boolean or null.</summary>
public sealed class ToonPrimitive : ToonValue
{
    internal static readonly ToonPrimitive NullInstance = new(ToonPrimitiveKind.Null, 0, 0, null);
    internal static readonly ToonPrimitive TrueInstance = new(ToonPrimitiveKind.Boolean, 1, 0, null);
    internal static readonly ToonPrimitive FalseInstance = new(ToonPrimitiveKind.Boolean, 0, 0, null);

    private readonly long _integer;
    private readonly double _double;
    private readonly string? _string;

    internal ToonPrimitive(ToonPrimitiveKind kind, long integer, double number, string? text)
    {
        Kind = kind;
        _integer = integer;
        _double = number;
        _string = text;
    }

    /// <summary>The kind of this primitive.</summary>
    public ToonPrimitiveKind Kind { get; }

    /// <summary>The boolean value; throws unless <see cref="Kind"/> is <see cref="ToonPrimitiveKind.Boolean"/>.</summary>
    public bool BooleanValue => Kind == ToonPrimitiveKind.Boolean ? _integer != 0 : throw WrongKind();

    /// <summary>The integer value; throws unless <see cref="Kind"/> is <see cref="ToonPrimitiveKind.Integer"/>.</summary>
    public long Int64Value => Kind == ToonPrimitiveKind.Integer ? _integer : throw WrongKind();

    /// <summary>The double value; throws unless <see cref="Kind"/> is <see cref="ToonPrimitiveKind.Double"/>.</summary>
    public double DoubleValue => Kind == ToonPrimitiveKind.Double ? _double : throw WrongKind();

    /// <summary>The string value; throws unless <see cref="Kind"/> is <see cref="ToonPrimitiveKind.String"/>.</summary>
    public string StringValue => Kind == ToonPrimitiveKind.String ? _string! : throw WrongKind();

    private InvalidOperationException WrongKind() => new($"The primitive is of kind {Kind}.");
}

/// <summary>An object: string keys in insertion order, no duplicates.</summary>
public sealed class ToonObject : ToonValue
{
    private readonly List<KeyValuePair<string, ToonValue>> _fields = [];
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    /// <summary>The fields in insertion order.</summary>
    public IReadOnlyList<KeyValuePair<string, ToonValue>> Fields => _fields;

    /// <summary>Appends a field; a duplicate key throws <see cref="ArgumentException"/>.</summary>
    public ToonObject Add(string key, ToonValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        if (!_index.TryAdd(key, _fields.Count))
        {
            throw new ArgumentException($"Duplicate TOON key '{key}'.", nameof(key));
        }

        _fields.Add(new KeyValuePair<string, ToonValue>(key, value));
        return this;
    }

    internal bool TryGet(string key, out ToonValue value)
    {
        if (_index.TryGetValue(key, out var i))
        {
            value = _fields[i].Value;
            return true;
        }

        value = null!;
        return false;
    }
}

/// <summary>An ordered array of values.</summary>
public sealed class ToonArray : ToonValue
{
    private readonly List<ToonValue> _items = [];

    /// <summary>The items in order.</summary>
    public IReadOnlyList<ToonValue> Items => _items;

    /// <summary>Appends an item.</summary>
    public ToonArray Add(ToonValue item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
        return this;
    }
}
